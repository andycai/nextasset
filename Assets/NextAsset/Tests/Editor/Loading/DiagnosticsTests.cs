using System;
using System.Collections.Generic;
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 状态转储：排障时要能回答「加载了什么、卡在哪、为什么失败」，且转储内容可以安全外发。
    /// </summary>
    [TestFixture]
    public class DiagnosticsTests
    {
        private static PackageManifest Manifest()
        {
            var assets = new[] { new AssetEntry("addr/0", 0, "bundle-a", new int[0]) };
            var bundles = new[] { new BundleEntry("bundle-a", "h", 1u, 4L, new[] { "addr/0" }, new[] { "base" }) };
            return new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets, bundles);
        }

        // 成功加载后转储应包含包名、清单规模与包体状态。
        [Test]
        public void Dump_IncludesPackageAndBundleState()
        {
            var files = new MemAccess();
            files.Seed("bundle-a", new byte[] { 1, 2, 3, 4 });
            var package = new ResourcePackage(
                "core", EPackageMode.Offline, Manifest(), files, null, new StubEngine(), LoadingSettings.Default);

            AssetHandle handle = package.LoadAssetAsync("addr/0", null, 100);
            PumpUntil(package, () => handle.IsDone);
            Assert.IsTrue(handle.IsSucceeded, handle.Error);

            string dump = package.DumpState();
            StringAssert.Contains("package: core", dump);
            StringAssert.Contains("assets=1", dump);
            StringAssert.Contains("bundle: bundle-a", dump);
            StringAssert.Contains("loaded=True", dump);

            handle.Release();
            package.Destroy();
        }

        // 失败时转储要带上错误原因，否则拿到 dump 也不知道为什么失败。
        [Test]
        public void Dump_IncludesFailureReason()
        {
            var files = new MemAccess();
            var package = new ResourcePackage(
                "core", EPackageMode.Offline, Manifest(), files, null, new StubEngine(), LoadingSettings.Default);

            AssetHandle handle = package.LoadAssetAsync("addr/0", null, 100);
            PumpUntil(package, () => handle.IsDone);
            Assert.IsTrue(handle.IsFailed);

            string dump = package.DumpState(failuresOnly: true);
            StringAssert.Contains("failed=True", dump);
            StringAssert.Contains("error=", dump);

            handle.Release();
            package.Destroy();
        }

        // 转储不得泄漏本地绝对路径：它会被贴进工单与聊天记录。
        [Test]
        public void Dump_DoesNotLeakAbsolutePaths()
        {
            var files = new MemAccess();
            files.Seed("bundle-a", new byte[] { 1, 2, 3, 4 });
            var package = new ResourcePackage(
                "core", EPackageMode.Offline, Manifest(), files, null, new StubEngine(), LoadingSettings.Default);

            AssetHandle handle = package.LoadAssetAsync("addr/0", null, 100);
            PumpUntil(package, () => handle.IsDone);

            string dump = package.DumpState();
            Assert.IsFalse(dump.Contains(Application.dataPath), "转储不得包含工程绝对路径");
            Assert.IsFalse(dump.Contains(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
                "转储不得包含用户目录");

            handle.Release();
            package.Destroy();
        }

        // Tick 期间销毁包不得抛异常：回调里销毁是常见用法，遍历必须对修改安全。
        [Test]
        public void Tick_AllowsPackageDestroyedDuringTick()
        {
            var files = new MemAccess();
            files.Seed("bundle-a", new byte[] { 1, 2, 3, 4 });
            NextAssetSystem.DestroyAll();
            NextAssetSystem.CreatePackage(
                "tick-destroy", EPackageMode.Offline, Manifest(), files, null, new StubEngine(), LoadingSettings.Default);

            Assert.DoesNotThrow(() =>
            {
                NextAssetSystem.Tick();
                NextAssetSystem.DestroyAll();
                NextAssetSystem.Tick();
            });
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
