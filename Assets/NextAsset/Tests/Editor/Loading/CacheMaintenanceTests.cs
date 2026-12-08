using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 缓存清理与未使用资源回收：长会话里必须能把旧版本的包体与无用资源真正放掉。
    /// 清理只删「当前清单不再引用」的文件——删掉在用包体不是清理，是破坏。
    /// </summary>
    [TestFixture]
    public class CacheMaintenanceTests
    {
        private string m_Root;

        [SetUp]
        public void SetUp()
        {
            m_Root = Path.Combine(Path.GetTempPath(), "NextAssetMaintenance", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_Root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(m_Root))
            {
                Directory.Delete(m_Root, true);
            }
        }

        private static PackageManifest Manifest(params string[] bundleNames)
        {
            var assets = new List<AssetEntry>();
            var bundles = new List<BundleEntry>();
            for (int i = 0; i < bundleNames.Length; i++)
            {
                string address = "addr/" + i;
                assets.Add(new AssetEntry(address, i, bundleNames[i], new int[0]));
                bundles.Add(new BundleEntry(bundleNames[i], "h", 1u, 4L, new[] { address }, new[] { "base" }));
            }

            return new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets.ToArray(), bundles.ToArray());
        }

        // 磁盘清理只删当前清单不引用的文件；旧版本残留被回收，在用的保留。
        [Test]
        public void ClearCache_Disk_RemovesOnlyStaleFiles()
        {
            var writable = new SandboxFileAccess(m_Root, "core");
            writable.WriteAllBytes("bundle-current", new byte[4]);
            writable.WriteAllBytes("bundle-old-version", new byte[4]);

            var package = new ResourcePackage(
                "core", EPackageMode.Online, Manifest("bundle-current"), null, writable, null, LoadingSettings.Default);

            ClearCacheOperation operation = package.ClearCacheAsync(ECacheClearScope.Disk);
            Pump(operation);

            Assert.IsTrue(operation.IsSucceeded, operation.Error);
            Assert.AreEqual(1, operation.DeletedFiles);
            Assert.IsTrue(writable.Exists("bundle-current"), "当前清单引用的包体不得删除");
            Assert.IsFalse(writable.Exists("bundle-old-version"), "旧版本残留应被回收");
            package.Destroy();
        }

        // 内存清理释放包体：清理后加载需要重新读盘。
        [Test]
        public void ClearCache_Memory_ReleasesBundles()
        {
            var files = new MemAccess();
            files.Seed("bundle-a", new byte[] { 1, 2, 3, 4 });
            var engine = new StubEngine();
            var package = new ResourcePackage(
                "core", EPackageMode.Offline, Manifest("bundle-a"), files, null, engine, LoadingSettings.Default);

            AssetHandle handle = package.LoadAssetAsync("addr/0", null, 100);
            PumpUntil(package, () => handle.IsDone);
            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.AreEqual(1, package.Cache.Loaders.Count);

            // 先释放句柄再清理：清理只回收引用归零的包体，仍被句柄持有的包体不应被强拆。
            handle.Release();
            int readsBefore = files.ReadCount;

            ClearCacheOperation clear = package.ClearCacheAsync(ECacheClearScope.Memory);
            Pump(clear);

            Assert.IsTrue(clear.IsSucceeded, clear.Error);
            Assert.AreEqual(1, clear.ReleasedBundles);

            AssetHandle again = package.LoadAssetAsync("addr/0", null, 100);
            PumpUntil(package, () => again.IsDone);
            Assert.IsTrue(again.IsSucceeded, again.Error);
            Assert.Greater(files.ReadCount, readsBefore, "内存清理后再次加载必须重新读包体");

            again.Release();
            package.Destroy();
        }

        // 未使用资源回收：引用归零的包体被释放，且操作以成功结束。
        // 用 UnityTest 而不是 Test：引擎的回收操作要真实帧推进才会完成，同步循环里 isDone 永远为假。
        [UnityTest]
        public System.Collections.IEnumerator UnloadUnusedAssets_ReleasesZeroReferenceBundles()
        {
            var files = new MemAccess();
            files.Seed("bundle-a", new byte[] { 1, 2, 3, 4 });
            var engine = new StubEngine();
            var package = new ResourcePackage(
                "core", EPackageMode.Offline, Manifest("bundle-a"), files, null, engine, LoadingSettings.Default);

            AssetHandle handle = package.LoadAssetAsync("addr/0", null, 100);
            PumpUntil(package, () => handle.IsDone);
            handle.Release();

            UnloadUnusedAssetsOperation unload = package.UnloadUnusedAssetsAsync();
            float deadline = Time.realtimeSinceStartup + 30f;
            while (!unload.IsDone && Time.realtimeSinceStartup < deadline)
            {
                AsyncOperation.AsyncOperationSystem.Tick();
                yield return null;
            }

            Assert.IsTrue(unload.IsDone, "回收操作应在限定时间内结束：" + unload.Error);
            Assert.IsTrue(unload.IsSucceeded, unload.Error);
            Assert.GreaterOrEqual(unload.ReleasedBundles, 1, "引用归零的包体应被回收");
            package.Destroy();
        }

        /// <summary>
        /// 包级清理/回收操作走全局操作系统（与 InstantiateAsync 同一条驱动线），
        /// 因此测试要推进 AsyncOperationSystem，而不是推进某个包的调度器。
        /// </summary>
        private static void Pump(AsyncOperation.AsyncOperationBase operation)
        {
            for (int i = 0; i < 200 && !operation.IsDone; i++)
            {
                AsyncOperation.AsyncOperationSystem.Tick();
            }
        }

        private static void PumpUntil(ResourcePackage package, Func<bool> condition)
        {
            for (int i = 0; i < 200 && !condition(); i++)
            {
                package.Tick();
            }
        }

        private sealed class MemAccess : IFileAccess
        {
            private readonly Dictionary<string, byte[]> m_Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            public int ReadCount { get; private set; }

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
                ReadCount++;
                return m_Files.TryGetValue(path, out byte[] data)
                    ? FileAccessResult<byte[]>.Ok(data)
                    : FileAccessResult<byte[]>.Fail("not found");
            }

            public FileAccessResult<Stream> OpenRead(string path)
            {
                return FileAccessResult<Stream>.Fail("unsupported");
            }

            public FileAccessResult WriteAllBytes(string path, byte[] data)
            {
                m_Files[path] = data;
                return FileAccessResult.Ok;
            }

            public FileAccessResult Delete(string path)
            {
                return m_Files.Remove(path) ? FileAccessResult.Ok : FileAccessResult.Fail("not found");
            }

            public IReadOnlyList<string> ListFiles(string path)
            {
                return new List<string>(m_Files.Keys);
            }

            public FileAccessResult<long> GetSize(string path)
            {
                return m_Files.TryGetValue(path, out byte[] data)
                    ? FileAccessResult<long>.Ok(data.Length)
                    : FileAccessResult<long>.Fail("not found");
            }
        }

        /// <summary>最小引擎替身：立即返回一个 GameObject，只用于驱动加载流程。</summary>
        private sealed class StubEngine : IAssetEngine
        {
            public bool TryResolveLoadName(string address, string assetPath, out string loadName)
            {
                loadName = assetPath;
                return !string.IsNullOrEmpty(assetPath);
            }

            public IEngineRequest CreateBundle(string bundleName, byte[] data, int priority)
            {
                return new Done(new GameObject("bundle"));
            }

        public IEngineRequest CreateBundleFromPath(string bundleName, string physicalPath, int priority)
        {
            return CreateBundle(bundleName, new byte[0], priority);
        }

            public IEngineRequest LoadAsset(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
            {
                return new Done(new GameObject("asset"));
            }

            public IEngineRequest LoadSubAssets(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
            {
                return new Done(new GameObject("sub"));
            }

            public IEngineRequest LoadAll(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
            {
                return new Done(new GameObject("all"));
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

                public AssetBundle Bundle => null;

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
    }
}
