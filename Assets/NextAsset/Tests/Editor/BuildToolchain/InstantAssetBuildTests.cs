using NextAsset.Editor.Build;
using NextAsset.Loading;
using NUnit.Framework;

namespace NextAsset.BuildToolchain.Tests
{
    /// <summary>
    /// 即时构建与调试器数据源。
    /// 即时构建的价值是「改一个资源不用等整包」，所以它必须：只收一个资源及其依赖、
    /// 产物落在与正式包分开的目录、包名是安全单段名、不可打包的资源明确拒绝。
    /// </summary>
    [TestFixture]
    public sealed class InstantAssetBuildTests
    {
        // 包名必须能当目录名用：路径分隔符与扩展名点号都要被替换掉。
        [Test]
        public void PackageNameFor_StaysSafeSingleSegment()
        {
            string name = InstantAssetBuild.PackageNameFor("Assets/Art/UI/Button.Prefab");

            Assert.IsFalse(name.Contains("/"), "包名不得含路径分隔符");
            Assert.IsFalse(name.Contains("\\"), "包名不得含路径分隔符");
            Assert.IsFalse(name.Contains("."), "包名不得含扩展名点号");
            Assert.IsFalse(name.Contains(".."), "包名不得含双点");
            StringAssert.StartsWith(InstantAssetBuild.PackageNamePrefix, name);
            Assert.AreEqual(name.ToLowerInvariant(), name, "包名应统一小写");
        }

        // 同目录同基名不同扩展名必须得到同一个包名前缀下的确定结果（不抛异常、不空）。
        [Test]
        public void PackageNameFor_IsStableForSameBaseName()
        {
            string a = InstantAssetBuild.PackageNameFor("Assets/Art/a.mat");
            string b = InstantAssetBuild.PackageNameFor("Assets/Art/a.tif");

            Assert.AreEqual(a, b, "同基名应得到同一个包名，扩展名不参与命名");
            Assert.IsNotEmpty(a);
        }

        // 脚本/程序集不进包：即时构建必须拒绝，而不是打出一个跑不起来的包。
        [Test]
        public void CreateParameters_RejectsNonPackableAssets()
        {
            Assert.IsNull(
                InstantAssetBuild.CreateParameters("Assets/NextAsset/Editor/CollectorWindow.cs", out string csError));
            Assert.IsNotEmpty(csError);

            Assert.IsNull(
                InstantAssetBuild.CreateParameters("README.md", out string outsideError),
                "工程外/非 Assets 路径必须拒绝");
            Assert.IsNotEmpty(outsideError);
        }

        // 不存在的资源要给出原因，不能构造出一份会失败的构建参数。
        [Test]
        public void CreateParameters_RejectsMissingAsset()
        {
            Assert.IsNull(
                InstantAssetBuild.CreateParameters("Assets/DoesNotExist/ghost.png", out string error));
            Assert.IsNotEmpty(error);
            StringAssert.Contains("不存在", error);
        }

        // 产物目录必须与正式输出分开：即时包不该被当成可发布产物。
        [Test]
        public void InstantOutputDirectory_IsSeparateFromReleaseOutput()
        {
            string instant = InstantAssetBuild.InstantOutputDirectory("instant_button");
            string release = BuildPaths.GetDefaultOutputDirectory(
                UnityEditor.EditorUserBuildSettings.activeBuildTarget, "core");

            Assert.IsFalse(
                instant.Replace('\\', '/').StartsWith(release.Replace('\\', '/')),
                "即时产物不得落在正式包目录下");
            StringAssert.Contains("Instant", instant);
        }

        // 调试器的数据源：包名快照是可遍历的只读视图，不改注册表内容。
        [Test]
        public void RegisteredPackageNames_IsAReadOnlySnapshot()
        {
            int before = NextAssetSystem.PackageCount;
            System.Collections.Generic.IReadOnlyList<string> names = NextAssetSystem.RegisteredPackageNames;

            Assert.AreEqual(before, names.Count, "包名快照数量应与注册表一致");
            Assert.AreEqual(before, NextAssetSystem.PackageCount, "读取快照不得改变注册表");
        }
    }
}
