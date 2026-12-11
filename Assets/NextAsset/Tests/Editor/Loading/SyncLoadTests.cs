using System;
using System.Collections.Generic;
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.Loading.Tests
{
    /// <summary>同步加载：返回即完成，不推进 Tick；来源不可同步时给出明确失败而不是挂起。</summary>
    public sealed class SyncLoadTests
    {
        [Test]
        public void 本地来源同步加载在调用返回时即完成()
        {
            var files = new FakeFileAccess();
            files.Add("core.bundle", new byte[] { 1, 2, 3, 4 });
            var engine = new FakeEngine { MainResult = new Texture2D(2, 2) };
            var package = LoadingTestKit.Package(
                EPackageMode.EditorSimulation, LoadingTestKit.Manifest("core.bundle", new AssetSpec("Assets/A.prefab", "A.prefab")),
                engine, files);

            AssetHandle handle = package.LoadAssetSync("Assets/A.prefab", typeof(Texture2D));

            Assert.IsTrue(handle.IsDone, "同步加载返回时必须已结束");
            Assert.IsTrue(handle.IsSucceeded, "同步加载应成功: " + handle.Error);
            Assert.AreSame(engine.MainResult, handle.Asset);
            Assert.AreEqual(1, engine.SyncAssetCount, "必须走引擎的同步资源接口");
            Assert.AreEqual(0, package.ActiveProviderCount, "同步路径不得留待下一帧解析的提供者");
        }

        [Test]
        public void 来源只能异步读取时同步加载明确失败()
        {
            var files = new FakeFileAccess();
            var engine = new FakeEngine();
            var manifest = LoadingTestKit.Manifest("core.bundle", new AssetSpec("Assets/A.prefab", "A.prefab"));
            var package = new ResourcePackage(
                "core", EPackageMode.Offline, manifest, files, files, engine,
                new LoadingSettings(30.0, NextAsset.Utility.NextAssetSettings.Default),
                null, null, new PendingPayloadProvider());

            AssetHandle handle = package.LoadAssetSync("Assets/A.prefab", typeof(GameObject));

            Assert.IsTrue(handle.IsDone);
            StringAssert.Contains("不支持同步读取", handle.Error);
            Assert.AreEqual(0, engine.SyncAssetCount, "来源拿不到字节时不得调用引擎");
        }

        [Test]
        public void 依赖包先于目标包同步装载()
        {
            var entry = new AssetEntry("Assets/A.prefab", 1, "A.prefab", new[] { 0 });
            var dependency = new BundleEntry("dependency.bundle", "hash1", 4L, Array.Empty<string>(), new[] { "base" });
            var target = new BundleEntry("core.bundle", "hash2", 4L, new[] { "Assets/A.prefab" }, new[] { "base" });
            var manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0",
                new[] { entry }, new[] { dependency, target });
            manifest.BuildIndices();

            var files = new FakeFileAccess();
            files.Add("dependency.bundle", new byte[] { 1 });
            files.Add("core.bundle", new byte[] { 2 });
            var engine = new FakeEngine();
            var package = LoadingTestKit.Package(EPackageMode.EditorSimulation, manifest, engine, files);

            AssetHandle handle = package.LoadAssetSync("Assets/A.prefab", typeof(GameObject));

            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.AreEqual(2, engine.SyncBundleSources.Count, "依赖包与目标包都必须建一次");
            StringAssert.Contains("dependency.bundle", engine.SyncBundleSources[0]);
            StringAssert.Contains("core.bundle", engine.SyncBundleSources[1]);
        }

        [Test]
        public void 引擎同步建包失败时句柄带错误且不留待解析提供者()
        {
            var files = new FakeFileAccess();
            files.Add("core.bundle", new byte[] { 1 });
            var engine = new FakeEngine();
            var package = LoadingTestKit.Package(
                EPackageMode.EditorSimulation, LoadingTestKit.Manifest("core.bundle", new AssetSpec("Assets/A.prefab", "A.prefab")),
                engine, files);
            engine.FailAsset = true;

            AssetHandle handle = package.LoadAssetSync("Assets/A.prefab", typeof(GameObject));

            Assert.IsTrue(handle.IsDone);
            Assert.IsTrue(handle.IsFailed);
            Assert.AreEqual(0, package.ActiveProviderCount);
        }

        /// <summary>永远处于 Pending 的来源：模拟 WebGL/小游戏上的 URL 读取。</summary>
        private sealed class PendingPayloadProvider : IBundlePayloadProvider
        {
            public object BeginFetch(string fileName)
            {
                return fileName;
            }

            public EPayloadFetchStatus TryTake(object handle, out byte[] payload, out string error)
            {
                payload = null;
                error = string.Empty;
                return EPayloadFetchStatus.Pending;
            }

            public void Abandon(object handle)
            {
            }
        }
    }
}
