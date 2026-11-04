using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 一站式初始化的可判定行为：三种模式各自的成功路径与「缺输入」失败路径。
    /// <para>
    /// 这里只用同步完成的路径（编辑器模拟成功、各类缺输入失败），联机全链与离线真产物
    /// 在播放模式的端到端用例里验——编辑模式跑网络会把「环境差异」混进「功能是否可用」的结论。
    /// </para>
    /// </summary>
    public sealed class BootstrapOperationTests
    {
        private const string PackageName = "bootstrap-test";

        [TearDown]
        public void TearDown()
        {
            NextAssetSystem.DestroyPackage(PackageName);
        }

        /// <summary>编辑器模拟：清单字节由调用方给，建包成功并回填版本号。</summary>
        [Test]
        public void EditorSimulation_With_Manifest_Bootstraps()
        {
            var operation = new PackageBootstrapOperation(
                PackageName, EPackageMode.EditorSimulation,
                new BootstrapOptions { EditorSimulationManifestBytes = ManifestBytes("2.3.4") });

            Assert.IsTrue(operation.WaitForCompletion(), operation.Error);
            Assert.IsNotNull(operation.Package, "建包成功后必须能取到包实例。");
            Assert.AreEqual("2.3.4", operation.Version, "版本号应取自清单。");
            Assert.AreSame(operation.Package, NextAssetSystem.GetPackage(PackageName));
        }

        /// <summary>编辑器模拟缺清单：不许猜一个空清单，必须说清该给哪个字段。</summary>
        [Test]
        public void EditorSimulation_Without_Manifest_Says_What_To_Give()
        {
            var operation = new PackageBootstrapOperation(PackageName, EPackageMode.EditorSimulation);

            Assert.IsFalse(operation.WaitForCompletion());
            StringAssert.Contains("EditorSimulationManifestBytes", operation.Error);
            Assert.IsNull(operation.Package);
        }

        /// <summary>联机缺远端地址：不许静默退化成本地加载。</summary>
        [Test]
        public void Online_Without_Remote_Address_Says_What_To_Give()
        {
            var operation = new PackageBootstrapOperation(PackageName, EPackageMode.Online);

            Assert.IsFalse(operation.WaitForCompletion());
            StringAssert.Contains("RemoteBaseUrl", operation.Error);
        }

        /// <summary>离线缺内置产物：错误必须点出缺的是哪个文件，而不是「建包失败」。</summary>
        [Test]
        public void Offline_Without_Builtin_Content_Names_The_Missing_File()
        {
            var operation = new PackageBootstrapOperation(PackageName, EPackageMode.Offline);

            Assert.IsFalse(operation.WaitForCompletion());
            StringAssert.Contains(".version", operation.Error, "错误必须点出缺的版本记录文件名。");
            Assert.IsNull(operation.Package);
        }

        /// <summary>
        /// 同名包已注册时必须失败：CreatePackage 会静默返回既有实例，
        /// 于是这次的清单被丢掉，现象是「改了资源没生效」。
        /// </summary>
        [Test]
        public void Existing_Package_Makes_Bootstrap_Fail_Instead_Of_Silently_Reusing()
        {
            PackageBootstrapOperation first = new PackageBootstrapOperation(
                PackageName, EPackageMode.EditorSimulation,
                new BootstrapOptions { EditorSimulationManifestBytes = ManifestBytes("1.0.0") });
            Assert.IsTrue(first.WaitForCompletion(), first.Error);

            PackageBootstrapOperation second = new PackageBootstrapOperation(
                PackageName, EPackageMode.EditorSimulation,
                new BootstrapOptions { EditorSimulationManifestBytes = ManifestBytes("1.0.1") });

            Assert.IsFalse(second.WaitForCompletion());
            StringAssert.Contains("DestroyPackage", second.Error, "错误必须给出可执行的下一步。");
        }

        private static byte[] ManifestBytes(string version)
        {
            var manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion, PackageName, version,
                new[] { new AssetEntry("ui/a", 0, "a.prefab", "assets/ui/a.prefab", new int[0]) },
                new[] { new BundleEntry("core.bundle", "h1", 0u, 4L, new[] { "ui/a" }, new[] { "base" }) },
                EFileNameStyle.HashName);
            manifest.BuildIndices();
            return ManifestSerializer.ToBytes(manifest);
        }
    }
}
