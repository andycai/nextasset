using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 依赖加载失败只能作用于本次请求：包加载器是共享对象，把 IsFailed 钉在它上面会让整个包变砖。
    /// </summary>
    public sealed class DependencyFailureIsolationTests
    {
        private static ResourcePackage CreatePackage(
            FakeEngine engine,
            FakeFileAccess files,
            System.Func<double> time)
        {
            var entries = new[]
            {
                new AssetEntry("shared/tex", 0, "tex.png", "assets/shared/tex.png", new int[0]),
                new AssetEntry("ui/button", 1, "button.prefab", "assets/ui/button.prefab", new[] { 0 }),
            };
            var bundles = new[]
            {
                new BundleEntry("shared.bundle", "h1", 4L, new[] { "shared/tex" }, new[] { "base" }),
                new BundleEntry("ui.bundle", "h2", 4L, new[] { "ui/button" }, new[] { "ui" }),
            };
            var manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0", entries, bundles);
            manifest.BuildIndices();

            return LoadingTestKit.Package(
                EPackageMode.Online, manifest, engine, files,
                new LoadingSettings(30.0, NextAssetSettings.Default), "core", time);
        }
        // 依赖包缺失导致失败后，补上依赖再重试必须成功：失败结论不能永久钉在被共享的包加载器上。
        [Test]
        public void DependencyFailure_DoesNotPoisonLaterLoads()
        {
            var files = new FakeFileAccess();
            files.Add("ui.bundle", new byte[] { 5, 6, 7, 8 }); // shared.bundle 初始缺失
            var engine = new FakeEngine();
            var asset = ScriptableObject.CreateInstance<ScriptableObject>();
            engine.MainResult = asset;

            ResourcePackage package = CreatePackage(engine, files, () => 100.0);

            AssetHandle first = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package, 4);
            Assert.IsTrue(first.IsFailed, "依赖包缺失时本次加载应失败");
            first.Release();

            // 依赖包补上（模拟下载完成）后重新加载同一寻址键。
            files.Add("shared.bundle", new byte[] { 1, 2, 3, 4 });
            AssetHandle second = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package, 6);

            Assert.IsTrue(second.IsSucceeded, "依赖补齐后重试仍失败：" + second.Error);

            Object.DestroyImmediate(asset);
        }

        // 一个资源缺依赖，不得污染同一个包里其它已经能加载的资源：
        // 包加载器是共享对象，把失败钉在它上面等于把整包标记成坏的。
        [Test]
        public void MissingDependency_DoesNotPoisonSharedBundleLoader()
        {
            var files = new FakeFileAccess();
            files.Add("shared.bundle", new byte[] { 1, 2, 3, 4 });
            files.Add("ui.bundle", new byte[] { 5, 6, 7, 8 });
            // extra.bundle 故意不加入文件来源：模拟依赖包缺失
            var engine = new FakeEngine();
            var asset = ScriptableObject.CreateInstance<ScriptableObject>();
            engine.MainResult = asset;

            var entries = new[]
            {
                new AssetEntry("shared/tex", 0, "tex.png", "assets/shared/tex.png", new int[0]),
                new AssetEntry("ui/button", 1, "button.prefab", "assets/ui/button.prefab", new int[0]),
                new AssetEntry("ui/broken", 1, "broken.prefab", "assets/ui/broken.prefab", new[] { 2 }),
                new AssetEntry("ui/other", 1, "other.prefab", "assets/ui/other.prefab", new int[0]),
            };
            var bundles = new[]
            {
                new BundleEntry("shared.bundle", "h1", 4L, new[] { "shared/tex" }, new[] { "base" }),
                new BundleEntry("ui.bundle", "h2", 4L, new[] { "ui/button", "ui/broken", "ui/other" }, new[] { "ui" }),
                new BundleEntry("extra.bundle", "h3", 4L, new[] { "extra/asset" }, new[] { "extra" }),
            };
            var manifest = new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", entries, bundles);
            manifest.BuildIndices();
            ResourcePackage package = LoadingTestKit.Package(
                EPackageMode.Online, manifest, engine, files, new LoadingSettings(30.0, NextAssetSettings.Default), "core", () => 100.0);

            AssetHandle good = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package, 4);
            Assert.IsTrue(good.IsSucceeded, good.Error);
            good.Release();
            LoadingTestKit.Pump(package, 1);

            AssetHandle broken = package.LoadAssetAsync("ui/broken", null, 100);
            LoadingTestKit.Pump(package, 4);
            Assert.IsTrue(broken.IsFailed, "缺依赖的资源应当失败");
            broken.Release();

            AssetHandle again = package.LoadAssetAsync("ui/other", null, 100);
            LoadingTestKit.Pump(package, 4);
            Assert.IsTrue(again.IsSucceeded, "同一包里其它资源被缺依赖的那次失败连累了：" + again.Error);

            Object.DestroyImmediate(asset);
        }
    }
}
