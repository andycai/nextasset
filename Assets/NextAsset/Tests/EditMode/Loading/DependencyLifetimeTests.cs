using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NextAsset.Loading.Tests
{
    /// <summary>依赖包的生命周期：依赖方还在使用时，依赖包不得被时间窗回收。</summary>
    public sealed class DependencyLifetimeTests
    {
        private static BundleLoader Find(ResourcePackage package, string bundleName)
        {
            for (int i = 0; i < package.Cache.Loaders.Count; i++)
            {
                if (package.Cache.Loaders[i].BundleName == bundleName)
                {
                    return package.Cache.Loaders[i];
                }
            }

            Assert.Fail("未找到包加载器: " + bundleName);
            return null;
        }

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
                EPackageMode.Online, manifest, engine, files, new LoadingSettings(30.0, NextAssetSettings.Default), "core", time);
        }

        // 依赖包没有任何提供者（它的引用来自依赖方的包），只看提供者计数会把它当成未使用。
        [Test]
        public void DependencyBundle_StaysLoadedWhileDependentIsInUse()
        {
            var files = new FakeFileAccess();
            files.Add("shared.bundle", new byte[] { 1, 2, 3, 4 });
            files.Add("ui.bundle", new byte[] { 5, 6, 7, 8 });
            var engine = new FakeEngine();
            var asset = ScriptableObject.CreateInstance<ScriptableObject>();
            engine.MainResult = asset;
            double now = 100.0;

            ResourcePackage package = CreatePackage(engine, files, () => now);
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package, 4);
            Assert.IsTrue(handle.IsSucceeded, handle.Error);

            BundleLoader shared = Find(package, "shared.bundle");
            Assert.IsTrue(shared.IsLoaded, "依赖包应已加载");

            now += 31.0;
            LoadingTestKit.Pump(package, 2);
            Assert.IsFalse(shared.IsUnloaded, "依赖方仍在使用时，依赖包被时间窗回收了");
            Assert.AreEqual(0, engine.UnloadBundleCount, "依赖方仍在使用时，不得释放依赖包的本机包体");

            handle.Release();
            for (int window = 0; window < 5 && !shared.IsUnloaded; window++)
            {
                now += 31.0;
                LoadingTestKit.Pump(package, 2);
            }

            Assert.IsTrue(Find(package, "ui.bundle").IsUnloaded, "依赖方卸载后应被回收");
            Assert.IsTrue(shared.IsUnloaded, "依赖方卸载后依赖包也应被回收");

            Object.DestroyImmediate(asset);
        }

        // 强制回收走的是另一条路径（UnloadUnusedAssets / 切场景通知），规则必须一致。
        [Test]
        public void ForceUnloadUnused_KeepsDependencyOfLiveDependent()
        {
            var files = new FakeFileAccess();
            files.Add("shared.bundle", new byte[] { 1, 2, 3, 4 });
            files.Add("ui.bundle", new byte[] { 5, 6, 7, 8 });
            var engine = new FakeEngine();
            var asset = ScriptableObject.CreateInstance<ScriptableObject>();
            engine.MainResult = asset;

            ResourcePackage package = CreatePackage(engine, files, () => 100.0);
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package, 4);
            Assert.IsTrue(handle.IsSucceeded, handle.Error);

            BundleLoader shared = Find(package, "shared.bundle");
            package.ForceUnloadUnused();

            Assert.IsFalse(shared.IsUnloaded, "强制回收把仍在使用的依赖包释放了");

            handle.Release();
            package.ForceUnloadUnused();
            package.ForceUnloadUnused();

            Assert.IsTrue(shared.IsUnloaded, "依赖方释放后强制回收应释放依赖包");

            Object.DestroyImmediate(asset);
        }
    }
}
