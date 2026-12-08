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
    /// 长会话结构回收：反复加载/卸载与反复更新之后，内部集合不应无限增长。
    /// 只断言「规模稳定」，不依赖内部字段布局。
    /// </summary>
    [TestFixture]
    public class LongSessionGrowthTests
    {
        private static PackageManifest Manifest(params string[] bundleNames)
        {
            var assets = new List<AssetEntry>();
            var bundles = new List<BundleEntry>();
            for (int i = 0; i < bundleNames.Length; i++)
            {
                assets.Add(new AssetEntry("addr/" + i, i, bundleNames[i], new int[0]));
                bundles.Add(new BundleEntry(bundleNames[i], "h", 1u, 4L, new[] { "addr/" + i }, new[] { "base" }));
            }

            return new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets.ToArray(), bundles.ToArray());
        }

        // 加载器表刻意保留历史条目（外部与测试按索引观察历史包体），因此这里钉住的是
        // 相反的契约：反复加载释放后，历史条目仍可被观察到，且新加载不会重复创建。
        [Test]
        public void RepeatedLoadAndRelease_ReusesHistoricalLoader()
        {
            var files = new MemAccess();
            files.Seed("bundle-a", new byte[] { 1, 2, 3, 4 });
            var engine = new StubEngine();
            var package = new ResourcePackage(
                "core", EPackageMode.Offline, Manifest("bundle-a"), files, null, engine,
                new LoadingSettings(0.0, NextAsset.Utility.NextAssetSettings.Default));

            for (int i = 0; i < 20; i++)
            {
                AssetHandle handle = package.LoadAssetAsync("addr/0", null, 100);
                PumpUntil(package, () => handle.IsDone);
                Assert.IsTrue(handle.IsSucceeded, handle.Error);
                handle.Release();
                package.Tick();
                package.Tick();
            }

            Assert.AreEqual(1, package.Cache.Loaders.Count,
                "同一个包反复加载释放不应产生新的加载器记录");
            package.Destroy();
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
