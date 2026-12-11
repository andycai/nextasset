using NUnit.Framework;

namespace NextAsset.Loading.Tests
{
    /// <summary>资源查询门面：只读预检，不推进加载，也不改变缓存状态。</summary>
    public sealed class AssetQueryTests
    {
        private static ResourcePackage NewPackage(string address = "Assets/A.prefab")
        {
            var files = new FakeFileAccess();
            return LoadingTestKit.Package(
                EPackageMode.EditorSimulation,
                LoadingTestKit.Manifest("core.bundle", new AssetSpec(address, "A.prefab")),
                new FakeEngine(),
                files);
        }

        [Test]
        public void 有效寻址键返回资源与所属包信息()
        {
            ResourcePackage package = NewPackage();

            Assert.IsTrue(package.IsLocationValid("Assets/A.prefab"));
            AssetInfo info = package.GetAssetInfo("Assets/A.prefab");

            Assert.IsTrue(info.IsValid);
            Assert.AreEqual("Assets/A.prefab", info.Address);
            Assert.AreEqual("A.prefab", info.AssetName);
            Assert.AreEqual("core.bundle", info.BundleName);
            Assert.AreEqual(0, info.BundleIndex);
        }

        [Test]
        public void 无效寻址键返回无效实例而不是抛异常()
        {
            ResourcePackage package = NewPackage();

            Assert.IsFalse(package.IsLocationValid("Assets/Missing.prefab"));
            Assert.IsFalse(package.GetAssetInfo("Assets/Missing.prefab").IsValid);
        }

        [Test]
        public void 包详情给出清单规模与版本()
        {
            ResourcePackage package = NewPackage();

            PackageDetails details = package.GetPackageDetails();

            Assert.AreEqual("core", details.PackageName);
            Assert.AreEqual("1.0.0", details.PackageVersion);
            Assert.AreEqual(1, details.AssetCount);
            Assert.AreEqual(1, details.BundleCount);
        }

        [Test]
        public void 包销毁后寻址键一律无效()
        {
            ResourcePackage package = NewPackage();
            package.Destroy();

            Assert.IsFalse(package.IsLocationValid("Assets/A.prefab"));
            Assert.IsFalse(package.GetAssetInfo("Assets/A.prefab").IsValid);
        }
    }
}
