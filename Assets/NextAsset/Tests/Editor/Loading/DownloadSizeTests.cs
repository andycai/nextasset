using System;
using System.Collections.Generic;
using NextAsset.Loading;
using NextAsset.Manifest;
using NUnit.Framework;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 下载体积的契约：一次计算里每个包体只计一次。
    /// 旧实现给每个包体新建一个「已访问」集合，去重形同虚设，同一个包体被多个入口引用时会被重复计入。
    /// </summary>
    [TestFixture]
    public sealed class DownloadSizeTests
    {
        // 主包体又出现在依赖列表里：只能算一次。
        [Test]
        public void GetDownloadSize_MainBundleRepeatedInDependencies_CountsOnce()
        {
            ResourcePackage package = Build(
                mainDependencyIndices: new[] { 0, 1 },
                out _);

            Assert.AreEqual(150L, package.GetDownloadSize("addr/main"), "主包体重复出现在依赖里不应重复计费");

            package.Destroy();
        }

        // 同一依赖被列两次：同样只算一次。
        [Test]
        public void GetDownloadSize_DuplicateDependencies_CountOnce()
        {
            ResourcePackage package = Build(
                mainDependencyIndices: new[] { 1, 1, 2 },
                out _);

            Assert.AreEqual(180L, package.GetDownloadSize("addr/main"), "重复的依赖索引不应重复计费");

            package.Destroy();
        }

        // 没有任何重复时，体积就是各包体之和：防止「去重」把不同包体误合成一个。
        [Test]
        public void GetDownloadSize_DistinctBundles_Sum()
        {
            ResourcePackage package = Build(
                mainDependencyIndices: new[] { 1, 2 },
                out _);

            Assert.AreEqual(180L, package.GetDownloadSize("addr/main"));

            package.Destroy();
        }

        private static ResourcePackage Build(int[] mainDependencyIndices, out FakeEngine engine)
        {
            var assets = new[]
            {
                new AssetEntry("addr/main", 0, "main", mainDependencyIndices),
            };
            var bundles = new[]
            {
                new BundleEntry("core", "h0", 1u, 100L, new[] { "addr/main" }, new[] { "base" }),
                new BundleEntry("dep-a", "h1", 1u, 50L, Array.Empty<string>(), new[] { "base" }),
                new BundleEntry("dep-b", "h2", 1u, 30L, Array.Empty<string>(), new[] { "base" }),
            };

            var manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets, bundles);
            manifest.BuildIndices();

            engine = new FakeEngine();
            var package = new ResourcePackage(
                "core", EPackageMode.Offline, manifest, new FakeFileAccess(), null, engine,
                new LoadingSettings(30.0, NextAsset.Utility.NextAssetSettings.Default));
            return package;
        }
    }
}
