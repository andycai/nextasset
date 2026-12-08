using System;
using System.Collections.Generic;
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;
using NUnit.Framework;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 异步字节供给：包体不是从本地文件同步读来的，而是跨帧取回（WebGL 与小游戏平台的实际形态）。
    /// 这里用可控替身复现「第一次轮询 Pend​ing、第二次才就绪」，验证加载器会等待而不是失败。
    /// </summary>
    [TestFixture]
    public class AsyncPayloadTests
    {
        private static PackageManifest Manifest()
        {
            var assets = new[] { new AssetEntry("ui/a", 0, "a.prefab", new int[0]) };
            var bundles = new[] { new BundleEntry("bundle-a", "h", 1u, 4L, new[] { "ui/a" }, new[] { "base" }) };
            return new PackageManifest(PackageManifest.CurrentFormatVersion, "web", "1.0.0", assets, bundles);
        }

        private static void Pump(ResourcePackage package, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                package.Tick();
            }
        }

        [Test]
        public void Destroy_AbandonsPendingPayloadImmediatelyAndOnlyOnce()
        {
            var provider = new DeferredPayloadProvider(new byte[] { 1 }, int.MaxValue);
            var engine = new RecordingEngine();
            var package = new ResourcePackage("web", EPackageMode.Offline, Manifest(),
                null, null, engine, LoadingSettings.Default, null, null, provider);
            var handle = package.LoadAssetAsync("ui/a", null, 100);
            Pump(package, 1);
            package.Destroy();
            package.Destroy();
            Assert.AreEqual(1, provider.AbandonCount);
            Assert.IsTrue(handle.IsFailed);
            Assert.AreEqual(0, package.Scheduler.PendingCount);
            Assert.AreEqual(0, package.Scheduler.RunningCount);
            Pump(package, 3);
            Assert.AreEqual(0, engine.BundleCreates);
        }

        [Test]
        public void Destroy_DrainsCustomPendingBundleAfterCompletion()
        {
            var engine = new FakeEngine { HoldBundleRequests = true };
            var files = new FakeFileAccess();
            files.Add("bundle-a", new byte[] { 1 });
            var package = new ResourcePackage("web", EPackageMode.Offline, Manifest(),
                files, null, engine, LoadingSettings.Default);
            package.LoadAssetAsync("ui/a", null, 100);
            Pump(package, 2);
            package.Destroy();
            Assert.AreEqual(0, engine.UnloadBundleCount);
            engine.ReleaseAllBundles();
            for (int i = 0; i < 4; i++) NextAsset.AsyncOperation.AsyncOperationSystem.Tick();
            Assert.AreEqual(1, engine.UnloadBundleCount);
        }

        // 跨帧就绪：加载在字节到齐之前保持进行中，到齐后成功。
        [Test]
        public void SlowProvider_IsAwaitedAcrossFrames()
        {
            var provider = new DeferredPayloadProvider(new byte[] { 1, 2, 3, 4 }, readyAfterPolls: 3);
            var engine = new RecordingEngine();
            var package = new ResourcePackage(
                "web", EPackageMode.Offline, Manifest(), null, null, engine, LoadingSettings.Default,
                null, null, provider);

            AssetHandle handle = package.LoadAssetAsync("ui/a", null, 100);
            Pump(package, 1);
            Assert.AreEqual(NextAsset.AsyncOperation.EOperationStatus.Running, handle.Status, "字节未到齐前不得判定完成");

            Pump(package, 10);
            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.IsNotNull(handle.Asset, "引擎应当拿到替身返回的资源");
            handle.Release();
            package.Destroy();
        }

        // 供给失败：错误原样传播到句柄，且不会尝试创建包体。
        [Test]
        public void FailingProvider_PropagatesError()
        {
            var provider = new DeferredPayloadProvider(null, readyAfterPolls: 1, error: "内置包体请求失败（HTTP 404）");
            var engine = new RecordingEngine();
            var package = new ResourcePackage(
                "web", EPackageMode.Offline, Manifest(), null, null, engine, LoadingSettings.Default,
                null, null, provider);

            AssetHandle handle = package.LoadAssetAsync("ui/a", null, 100);
            Pump(package, 5);

            Assert.IsTrue(handle.IsFailed);
            StringAssert.Contains("404", handle.Error);
            Assert.AreEqual(0, engine.BundleCreates, "取字节失败时不得创建空包体");
            handle.Release();
            package.Destroy();
        }

        // 未注入供给器时行为不变：默认走本地文件读取，缺失即失败并说明。
        [Test]
        public void DefaultProvider_StillReadsFromFileAccess()
        {
            var files = new MemoryAccess();
            files.Seed("bundle-a", new byte[] { 9, 9, 9, 9 });
            var engine = new RecordingEngine();
            var package = new ResourcePackage(
                "local", EPackageMode.Offline, Manifest(), files, null, engine, LoadingSettings.Default);

            AssetHandle handle = package.LoadAssetAsync("ui/a", null, 100);
            Pump(package, 5);

            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.AreEqual(1, engine.BundleCreates);
            handle.Release();
            package.Destroy();
        }

        /// <summary>跨帧供给替身：前 N 次轮询返回 Pending，之后成功或失败。</summary>
        private sealed class DeferredPayloadProvider : IBundlePayloadProvider
        {
            public int AbandonCount;
            private readonly byte[] m_Payload;
            private readonly int m_ReadyAfterPolls;
            private readonly string m_Error;

            public DeferredPayloadProvider(byte[] payload, int readyAfterPolls, string error = null)
            {
                m_Payload = payload;
                m_ReadyAfterPolls = readyAfterPolls;
                m_Error = error;
            }

            public object BeginFetch(string fileName)
            {
                return new Fetch();
            }

            public EPayloadFetchStatus TryTake(object handle, out byte[] payload, out string error)
            {
                payload = null;
                error = string.Empty;
                var fetch = (Fetch)handle;
                fetch.Polls++;
                if (fetch.Polls < m_ReadyAfterPolls)
                {
                    return EPayloadFetchStatus.Pending;
                }

                if (m_Payload == null)
                {
                    error = m_Error ?? "取字节失败";
                    return EPayloadFetchStatus.Failed;
                }

                payload = m_Payload;
                return EPayloadFetchStatus.Succeeded;
            }

            public void Abandon(object handle)
            {
                AbandonCount++;
            }

            private sealed class Fetch
            {
                public int Polls;
            }
        }

        /// <summary>记录包体创建次数的最小引擎替身。</summary>
        private sealed class RecordingEngine : IAssetEngine
        {
            public int BundleCreates { get; private set; }

            public bool TryResolveLoadName(string address, string assetPath, out string loadName)
            {
                loadName = assetPath;
                return !string.IsNullOrEmpty(assetPath);
            }

            public IEngineRequest CreateBundle(string bundleName, byte[] data, int priority)
            {
                BundleCreates++;
                return new Done(new UnityEngine.GameObject("bundle"));
            }

        public IEngineRequest CreateBundleFromPath(string bundleName, string physicalPath, int priority)
        {
            return CreateBundle(bundleName, new byte[0], priority);
        }

            public IEngineRequest LoadAsset(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
            {
                return new Done(new UnityEngine.GameObject("asset"));
            }

            public IEngineRequest LoadSubAssets(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
            {
                return new Done(new UnityEngine.GameObject("sub"));
            }

            public IEngineRequest LoadAll(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
            {
                return new Done(new UnityEngine.GameObject("all"));
            }

            public IEngineRequest LoadScene(string scenePath, UnityEngine.SceneManagement.LoadSceneMode mode, int priority)
            {
                return new Done(null);
            }

            public void UnloadScene(UnityEngine.SceneManagement.Scene scene)
            {
            }

            public void UnloadBundle(IEngineRequest bundleRequest)
            {
            }

            private sealed class Done : IEngineRequest
            {
                private readonly UnityEngine.Object m_Result;

                public Done(UnityEngine.Object result)
                {
                    m_Result = result;
                }

                public int Priority { get; set; }

                public bool IsDone => true;

                public bool IsSucceeded => true;

                public string Error => string.Empty;

                public float Progress => 1f;

                public UnityEngine.AssetBundle Bundle => null;

                public UnityEngine.Object Result => m_Result;

                public UnityEngine.Object[] AllResults => new[] { m_Result };

                public UnityEngine.SceneManagement.Scene Scene => default;

                public UnityEngine.AsyncOperation NativeOperation => null;

                public bool AllowSceneActivation
                {
                    set { }
                }
            }
        }

        /// <summary>只实现读取能力的内存来源。</summary>
        private sealed class MemoryAccess : IFileAccess
        {
            private readonly Dictionary<string, byte[]> m_Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            public void Seed(string path, byte[] data)
            {
                m_Files[path] = data;
            }

            public bool Exists(string path)
            {
                return m_Files.ContainsKey(path);
            }

            public FileAccessResult<byte[]> ReadAllBytes(string path)
            {
                return m_Files.TryGetValue(path, out byte[] data)
                    ? FileAccessResult<byte[]>.Ok(data)
                    : FileAccessResult<byte[]>.Fail("not found");
            }

            public FileAccessResult<System.IO.Stream> OpenRead(string path)
            {
                return FileAccessResult<System.IO.Stream>.Fail("unsupported");
            }

            public FileAccessResult WriteAllBytes(string path, byte[] data)
            {
                return FileAccessResult.Fail("read only");
            }

            public FileAccessResult Delete(string path)
            {
                return FileAccessResult.Fail("read only");
            }

            public IReadOnlyList<string> ListFiles(string path)
            {
                return Array.Empty<string>();
            }

            public FileAccessResult<long> GetSize(string path)
            {
                return m_Files.TryGetValue(path, out byte[] data)
                    ? FileAccessResult<long>.Ok(data.Length)
                    : FileAccessResult<long>.Fail("not found");
            }
        }
    }
}
