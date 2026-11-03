using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.Loading.Tests
{
    /// <summary>多包隔离：同名寻址键不串包。</summary>
    public sealed class MultiPackageTests
    {
        // AC-18：两个包用相同寻址键加载同名资源，各自返回所属包的资源。
        [Test]
        public void AC18_TwoPackages_SameAddress_DoNotCrossTalk()
        {
            var firstAsset = ScriptableObject.CreateInstance<ScriptableObject>();
            var secondAsset = ScriptableObject.CreateInstance<ScriptableObject>();
            double now = 0.0;

            var firstFiles = new FakeFileAccess();
            firstFiles.Add("first.bundle", new byte[] { 1, 1, 1, 1 });
            var firstEngine = new FakeEngine { MainResult = firstAsset };
            PackageManifest firstManifest = LoadingTestKit.Manifest("first.bundle",
                new AssetSpec("ui/button", "Assets/UI/Button.prefab"));
            ResourcePackage first = LoadingTestKit.Package(EPackageMode.Online, firstManifest,
                firstEngine, firstFiles, null, "first", () => now);

            var secondFiles = new FakeFileAccess();
            secondFiles.Add("second.bundle", new byte[] { 2, 2, 2, 2 });
            var secondEngine = new FakeEngine { MainResult = secondAsset };
            PackageManifest secondManifest = LoadingTestKit.Manifest("second.bundle",
                new AssetSpec("ui/button", "Assets/UI/Button.prefab"));
            ResourcePackage second = LoadingTestKit.Package(EPackageMode.Online, secondManifest,
                secondEngine, secondFiles, null, "second", () => now);

            AssetHandle firstHandle = first.LoadAssetAsync("ui/button", null, 100);
            AssetHandle secondHandle = second.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(first);
            LoadingTestKit.Pump(second);

            Assert.IsTrue(firstHandle.IsSucceeded, firstHandle.Error);
            Assert.IsTrue(secondHandle.IsSucceeded, secondHandle.Error);
            Assert.AreSame(firstAsset, firstHandle.Asset);
            Assert.AreSame(secondAsset, secondHandle.Asset);
            Assert.AreNotSame(firstHandle.Asset, secondHandle.Asset);
            Assert.AreEqual("first.bundle", first.Cache.Loaders[0].BundleName);
            Assert.AreEqual("second.bundle", second.Cache.Loaders[0].BundleName);
            Assert.AreEqual(1, firstEngine.CreateBundleCount);
            Assert.AreEqual(1, secondEngine.CreateBundleCount);

            UnityEngine.Object.DestroyImmediate(firstAsset);
            UnityEngine.Object.DestroyImmediate(secondAsset);
        }

        // 设计驱动入口：宿主每帧调用 NextAssetSystem.Tick() 即可推进已注册包的加载。
        [Test]
        public void NextAssetSystem_Tick_DrivesRegisteredPackage()
        {
            var files = new FakeFileAccess();
            files.Add("drive.bundle", new byte[] { 1, 2, 3, 4 });
            var engine = new FakeEngine();
            var asset = ScriptableObject.CreateInstance<ScriptableObject>();
            engine.MainResult = asset;
            PackageManifest manifest = LoadingTestKit.Manifest("drive.bundle",
                new AssetSpec("ui/drive", "Assets/UI/Drive.prefab"));

            ResourcePackage package = NextAssetSystem.CreatePackage("drive", EPackageMode.Online, manifest,
                files, files, engine, new LoadingSettings(30.0, NextAssetSettings.Default));
            try
            {
                AssetHandle handle = package.LoadAssetAsync("ui/drive", null, NextAssetSettings.NormalPriority);
                Assert.IsFalse(handle.IsDone, "未驱动前不得完成");

                NextAssetSystem.Tick();
                NextAssetSystem.Tick();

                Assert.IsTrue(handle.IsSucceeded, handle.Error);
                Assert.AreSame(asset, handle.Asset);
            }
            finally
            {
                NextAssetSystem.DestroyPackage("drive");
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }
    }
}
