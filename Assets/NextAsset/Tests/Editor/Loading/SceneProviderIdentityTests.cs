using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEngine.SceneManagement;

namespace NextAsset.Loading.Tests
{
    /// <summary>场景提供者的身份：加载模式属于语义，不能被复用键吃掉。</summary>
    public sealed class SceneProviderIdentityTests
    {
        // NA-3：同地址两个场景句柄共享一个提供者，任一句柄卸载不得把场景从另一个仍在用的句柄下面抽走。
        // 否则幸存句柄会处于「状态有效、场景已卸载」的矛盾态。
        [Test]
        public void TwoSceneHandles_UnloadingOneKeepsSceneForSurvivor()
        {
            var files = new FakeFileAccess();
            files.Add("scene.bundle", new byte[] { 1, 2, 3, 4 });
            var engine = new FakeEngine();

            var entries = new[] { new AssetEntry("scene/level", 0, "level.unity", "assets/scene/level.unity", new int[0]) };
            var bundles = new[] { new BundleEntry("scene.bundle", "h", 4L, new[] { "scene/level" }, new[] { "scene" }) };
            var manifest = new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", entries, bundles);
            manifest.BuildIndices();
            ResourcePackage package = LoadingTestKit.Package(
                EPackageMode.Online, manifest, engine, files, new LoadingSettings(30.0, NextAssetSettings.Default), "core", () => 100.0);

            SceneHandle first = package.LoadSceneAsync("scene/level", LoadSceneMode.Single, true, 100);
            SceneHandle second = package.LoadSceneAsync("scene/level", LoadSceneMode.Single, true, 100);
            LoadingTestKit.Pump(package, 4);
            Assert.IsTrue(first.IsSucceeded, first.Error);
            Assert.IsTrue(second.IsSucceeded, second.Error);
            Assert.AreEqual(1, package.ProviderCount, "同地址同模式必须共享提供者");

            first.Unload();
            LoadingTestKit.Pump(package, 2);

            Assert.AreEqual(0, engine.UnloadSceneCount, "还有句柄在用，场景不得卸载");
            Assert.IsTrue(second.IsValid, "幸存句柄必须仍然可用");

            second.Unload();
            LoadingTestKit.Pump(package, 2);
            Assert.AreEqual(1, engine.UnloadSceneCount, "最后一个句柄释放时才卸载场景");
            package.Destroy();
        }

        // 场景加载模式属于加载语义的一部分：Single 与 Additive 不能共享同一个提供者。
        [Test]
        public void SceneLoadMode_IsPartOfProviderIdentity()
        {
            var files = new FakeFileAccess();
            files.Add("scene.bundle", new byte[] { 1, 2, 3, 4 });
            var engine = new FakeEngine();

            var entries = new[] { new AssetEntry("scene/level", 0, "level.unity", "assets/scene/level.unity", new int[0]) };
            var bundles = new[] { new BundleEntry("scene.bundle", "h", 4L, new[] { "scene/level" }, new[] { "scene" }) };
            var manifest = new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", entries, bundles);
            manifest.BuildIndices();
            ResourcePackage package = LoadingTestKit.Package(
                EPackageMode.Online, manifest, engine, files, new LoadingSettings(30.0, NextAssetSettings.Default), "core", () => 100.0);

            package.LoadSceneAsync("scene/level", LoadSceneMode.Single, true, 100);
            package.LoadSceneAsync("scene/level", LoadSceneMode.Additive, true, 100);
            LoadingTestKit.Pump(package, 4);

            Assert.AreEqual(2, package.ProviderCount, "Single 与 Additive 必须各自持有提供者");
            Assert.AreEqual(2, engine.ScenePriorities.Count, "两种模式各应发起一次场景加载");
            foreach (var request in engine.SceneRequests) request.Hold();
            package.Destroy();
            foreach (var request in engine.SceneRequests)
            {
                Assert.IsTrue(request.AllowSceneActivation, "销毁应解除激活屏障");
                request.Complete();
            }
            for (int i = 0; i < 4; i++) NextAsset.AsyncOperation.AsyncOperationSystem.Tick();
            Assert.AreEqual(2, engine.UnloadSceneCount, "销毁后不能遗留已创建的场景");
        }
    }
}
