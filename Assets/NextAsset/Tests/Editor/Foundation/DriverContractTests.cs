using System;
using System.Collections;
using System.Collections.Generic;
using NextAsset.AsyncOperation;
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NextAsset.Foundation.Tests
{
    /// <summary>
    /// 两条驱动线的契约：全局操作系统与包级调度器互不替代。
    /// 这里把「只推一条会怎样」写成断言，避免宿主漏推一条时只能靠现象排查。
    /// </summary>
    [TestFixture]
    public class DriverContractTests
    {
        [SetUp]
        public void SetUp()
        {
            AsyncOperationSystem.ResetForTests();
        }

        [TearDown]
        public void TearDown()
        {
            AsyncOperationSystem.ResetForTests();
            NextAssetSystem.DestroyAll();
        }

        [Test]
        public void ManualTakeover_DisablesBothAutoDriveEntrypoints()
        {
            NextAssetSystem.ResetAutoDriveForTests();
            NextAssetSystem.EnsureAutoDrive();
            AsyncOperationSystem.EnsureAutoDrive();
            AsyncOperationSystem.ManualTick();
            Assert.IsFalse(NextAssetSystem.IsAutoDriveActive);
            Assert.IsFalse(AsyncOperationSystem.IsAutoDriveActive);
            NextAssetSystem.EnsureAutoDrive();
            Assert.IsFalse(NextAssetSystem.IsAutoDriveActive);
        }

        // 提交到全局调度器的操作只由全局驱动推进：包级 Tick 不会推进它。
        [Test]
        public void GlobalOperation_IsDrivenByUnifiedTick()
        {
            var operation = new ProbeOperation();
            AsyncOperationSystem.Submit(operation);

            for (int i = 0; i < 5; i++)
            {
                NextAssetSystem.Tick();
            }

            Assert.IsTrue(operation.IsDone, "统一 Tick 必须同时推进全局调度器");

            for (int i = 0; i < 5; i++)
            {
                AsyncOperationSystem.ManualTick();
            }

            Assert.IsTrue(operation.IsSucceeded, "全局驱动应推进该操作");
        }

        // 包的加载由包级 Tick 推进：只推全局调度器不会让资源加载完成。
        [Test]
        public void PackageLoad_IsDrivenOnlyByPackageTick()
        {
            var files = new MemAccess();
            files.Seed("bundle-a", new byte[] { 1, 2, 3, 4 });
            var manifest = Manifest();
            var package = new ResourcePackage(
                "core", EPackageMode.Offline, manifest, files, null, new StubEngine(), LoadingSettings.Default);

            AssetHandle handle = package.LoadAssetAsync("addr/0", null, 100);
            for (int i = 0; i < 5; i++)
            {
                AsyncOperationSystem.ManualTick();
            }

            Assert.IsFalse(handle.IsDone, "全局 Tick 不应推进包内加载");

            for (int i = 0; i < 5; i++)
            {
                package.Tick();
            }

            Assert.IsTrue(handle.IsSucceeded, "包级 Tick 应推进加载");
            handle.Release();
            package.Destroy();
        }

        // 依赖成环不得炸帧：非法边被拒绝并记录，而不是抛异常。
        [Test]
        public void CyclicDependency_IsRejectedWithoutThrowing()
        {
            var registry = new SharedWorkRegistry();
            var root = new object();
            registry.RegisterRequester("a", root, 100);

            Assert.IsTrue(registry.AddDependency("b", "a"));
            Assert.IsFalse(registry.AddDependency("a", "b"), "成环的边必须被拒绝");
            StringAssert.Contains("成环", registry.LastSkippedDependency);

            Assert.DoesNotThrow(() => registry.TryGetBasePriority("a", out int _));
        }

        // 自依赖同样被拒绝，而不是抛异常。
        [Test]
        public void SelfDependency_IsRejectedWithoutThrowing()
        {
            var registry = new SharedWorkRegistry();
            var root = new object();
            registry.RegisterRequester("a", root, 100);

            Assert.IsFalse(registry.AddDependency("a", "a"));
            StringAssert.Contains("自身", registry.LastSkippedDependency);
        }

        private static PackageManifest Manifest()
        {
            var assets = new[] { new AssetEntry("addr/0", 0, "bundle-a", new int[0]) };
            var bundles = new[] { new BundleEntry("bundle-a", "h", 1u, 4L, new[] { "addr/0" }, new[] { "base" }) };
            return new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets, bundles);
        }

        private sealed class ProbeOperation : AsyncOperationBase
        {
            protected override void OnUpdate()
            {
                SetSucceeded();
            }
        }

        private sealed class MemAccess : IFileAccess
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
