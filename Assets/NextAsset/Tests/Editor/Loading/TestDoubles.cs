using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.FileAccess;
using NextAsset.Manifest;
using NextAsset.Loading;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NextAsset.Loading.Tests
{
    /// <summary>内存文件来源：记录读取次数，供引用计数与延迟卸载测试使用。</summary>
    public sealed class FakeFileAccess : IFileAccess
    {
        public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        public readonly List<string> ReadPaths = new List<string>();

        public int ReadCount => ReadPaths.Count;

        public void Add(string path, byte[] data)
        {
            Files[path] = data;
        }

        public bool Exists(string path)
        {
            return Files.ContainsKey(path);
        }

        public FileAccessResult<byte[]> ReadAllBytes(string path)
        {
            if (!Files.TryGetValue(path, out byte[] data))
            {
                return FileAccessResult<byte[]>.Fail("文件不存在: " + path);
            }

            ReadPaths.Add(path);
            return FileAccessResult<byte[]>.Ok(data);
        }

        public FileAccessResult<Stream> OpenRead(string path)
        {
            if (!Files.TryGetValue(path, out byte[] data))
            {
                return FileAccessResult<Stream>.Fail("文件不存在: " + path);
            }

            ReadPaths.Add(path);
            return FileAccessResult<Stream>.Ok(new MemoryStream(data, false));
        }

        public FileAccessResult WriteAllBytes(string path, byte[] data)
        {
            Files[path] = data;
            return FileAccessResult.Ok;
        }

        public FileAccessResult Delete(string path)
        {
            Files.Remove(path);
            return FileAccessResult.Ok;
        }

        public IReadOnlyList<string> ListFiles(string path)
        {
            var result = new List<string>();
            foreach (string key in Files.Keys)
            {
                if (path == null || key.StartsWith(path, StringComparison.Ordinal))
                {
                    result.Add(key);
                }
            }

            return result;
        }

        public FileAccessResult<long> GetSize(string path)
        {
            return Files.TryGetValue(path, out byte[] data)
                ? FileAccessResult<long>.Ok(data.LongLength)
                : FileAccessResult<long>.Fail("文件不存在: " + path);
        }
    }

    /// <summary>可控引擎请求：优先级可观测、完成时机可控、结果可配置。</summary>
    public sealed class FakeRequest : IEngineRequest
    {
        private bool m_Done = true;
        private bool m_Succeeded = true;

        public int Priority { get; set; }

        public bool IsDone => m_Done;

        public bool IsSucceeded => m_Done && m_Succeeded;

        public string Error => m_Succeeded ? string.Empty : "替身请求失败";

        /// <summary>进行中的进度；由测试显式设置，用来观测句柄进度是否跟随引擎请求。</summary>
        public float ProgressValue { get; set; }

        public float Progress => IsSucceeded ? 1f : ProgressValue;

        public AssetBundle Bundle => null;

        public UnityEngine.Object Result { get; set; }

        public UnityEngine.Object[] AllResults { get; set; } = Array.Empty<UnityEngine.Object>();

        public Scene Scene => default;

        public UnityEngine.AsyncOperation NativeOperation => null;

        public bool AllowSceneActivation { get; set; }

        public List<bool> ActivationWrites { get; } = new List<bool>();

        public void Complete()
        {
            m_Done = true;
        }

        public void Hold()
        {
            m_Done = false;
        }

        public static FakeRequest Fail()
        {
            return new FakeRequest { m_Succeeded = false };
        }
    }

    /// <summary>可控引擎：记录每次请求的优先级与包创建次数，可选择让请求停留在未完成状态。</summary>
    public sealed class FakeEngine : IAssetEngine, ISyncAssetEngine
    {
        public readonly List<int> BundlePriorities = new List<int>();
        public readonly List<int> AssetPriorities = new List<int>();
        public readonly List<int> ScenePriorities = new List<int>();
        public readonly List<FakeRequest> BundleRequests = new List<FakeRequest>();
        public readonly List<FakeRequest> SceneRequests = new List<FakeRequest>();

        public int CreateBundleCount { get; private set; }

        /// <summary>按物理路径建包的调用实参（"路径|包名"），为空表示调用方走的是字节供给口。</summary>
        public readonly List<string> BundlePaths = new List<string>();

        public UnityEngine.Object MainResult { get; set; }

        public UnityEngine.Object[] SubResults { get; set; } = Array.Empty<UnityEngine.Object>();

        public bool FailAsset { get; set; }

        /// <summary>为真时包创建请求保持未完成，用于观测并发准入。</summary>
        public bool HoldBundleRequests { get; set; }

        /// <summary>为真时资源加载请求保持未完成，用于观测句柄进度。</summary>
        public bool HoldAssetRequests { get; set; }

        /// <summary>当前被扣住的资源加载请求。</summary>
        public readonly List<FakeRequest> HeldAssetRequests = new List<FakeRequest>();

        public void SetAssetRequestProgress(float value)
        {
            for (int i = 0; i < HeldAssetRequests.Count; i++)
            {
                HeldAssetRequests[i].ProgressValue = value;
            }
        }

        public void ReleaseHeldAssetRequests()
        {
            for (int i = 0; i < HeldAssetRequests.Count; i++)
            {
                HeldAssetRequests[i].Complete();
            }

            HeldAssetRequests.Clear();
        }

        /// <summary>当前未完成的包创建请求数量。</summary>
        public int InFlightBundleCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < BundleRequests.Count; i++)
                {
                    if (!BundleRequests[i].IsDone)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>加载接口收到的包创建请求实参；为 null 表示调用方没有把包传下去。</summary>
        public readonly List<IEngineRequest> BundleRequestArgs = new List<IEngineRequest>();

        /// <summary>真实释放本机包体的调用次数。</summary>
        public int UnloadBundleCount { get; private set; }

        public void ReleaseAllBundles()
        {
            for (int i = 0; i < BundleRequests.Count; i++)
            {
                BundleRequests[i].Complete();
            }
        }

        public bool TryResolveLoadName(string address, string assetName, out string loadName)
        {
            loadName = assetName;
            return !string.IsNullOrEmpty(assetName);
        }

        public IEngineRequest CreateBundle(string bundleName, byte[] data, int priority)
        {
            CreateBundleCount++;
            BundlePriorities.Add(priority);
            var request = new FakeRequest { Priority = priority };
            if (HoldBundleRequests)
            {
                request.Hold();
            }

            BundleRequests.Add(request);
            return request;
        }

        public IEngineRequest CreateBundleFromPath(string bundleName, string physicalPath, int priority)
        {
            BundlePaths.Add(physicalPath + "|" + bundleName);
            BundlePriorities.Add(priority);
            var request = new FakeRequest { Priority = priority };
            if (HoldBundleRequests)
            {
                request.Hold();
            }

            BundleRequests.Add(request);
            return request;
        }

        public IEngineRequest LoadAsset(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            AssetPriorities.Add(priority);
            BundleRequestArgs.Add(bundleRequest);
            if (bundleRequest == null)
            {
                // 与真实引擎一致：没有包创建请求就必须判失败，替身不得容忍 null。
                return FakeRequest.Fail();
            }

            if (FailAsset)
            {
                return FakeRequest.Fail();
            }

            var request = new FakeRequest { Priority = priority, Result = MainResult };
            if (HoldAssetRequests)
            {
                request.Hold();
                HeldAssetRequests.Add(request);
            }

            return request;
        }

        public IEngineRequest LoadSubAssets(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            AssetPriorities.Add(priority);
            BundleRequestArgs.Add(bundleRequest);
            if (bundleRequest == null)
            {
                return FakeRequest.Fail();
            }

            if (FailAsset)
            {
                return FakeRequest.Fail();
            }

            return new FakeRequest { Priority = priority, AllResults = SubResults };
        }

        /// <summary>整包加载调用次数：用于钉住 AllAssets 句柄走的是整包接口而不是子资源接口。</summary>
        public int LoadAllCount { get; private set; }

        public IEngineRequest LoadAll(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            LoadAllCount++;
            AssetPriorities.Add(priority);
            BundleRequestArgs.Add(bundleRequest);
            if (bundleRequest == null)
            {
                return FakeRequest.Fail();
            }

            if (FailAsset)
            {
                return FakeRequest.Fail();
            }

            return new FakeRequest { Priority = priority, AllResults = SubResults, Result = MainResult };
        }

        public void UnloadBundle(IEngineRequest bundleRequest)
        {
            UnloadBundleCount++;
        }

        public IEngineRequest LoadScene(string scenePath, LoadSceneMode mode, int priority)
        {
            ScenePriorities.Add(priority);
            var request = new FakeRequest { Priority = priority };
            SceneRequests.Add(request);
            return request;
        }

        public int UnloadSceneCount { get; private set; }
        public void UnloadScene(Scene scene)
        {
            UnloadSceneCount++;
        }

        /// <summary>同步建包调用实参（"路径|包名"或"bytes|包名"）。</summary>
        public readonly List<string> SyncBundleSources = new List<string>();

        /// <summary>同步资源加载调用次数，按接口区分。</summary>
        public int SyncAssetCount { get; private set; }
        public int SyncSubAssetsCount { get; private set; }
        public int SyncAllCount { get; private set; }

        public IEngineRequest CreateBundleImmediate(string bundleName, byte[] data, int priority)
        {
            SyncBundleSources.Add("bytes|" + bundleName);
            BundlePriorities.Add(priority);
            return new FakeRequest { Priority = priority };
        }

        public IEngineRequest CreateBundleFromPathImmediate(string bundleName, string physicalPath, int priority)
        {
            SyncBundleSources.Add(physicalPath + "|" + bundleName);
            BundlePriorities.Add(priority);
            return new FakeRequest { Priority = priority };
        }

        public IEngineRequest LoadAssetImmediate(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            SyncAssetCount++;
            if (bundleRequest == null || !bundleRequest.IsDone || !bundleRequest.IsSucceeded)
            {
                return FakeRequest.Fail();
            }

            return FailAsset
                ? FakeRequest.Fail()
                : new FakeRequest { Priority = priority, Result = MainResult };
        }

        public IEngineRequest LoadSubAssetsImmediate(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            SyncSubAssetsCount++;
            if (bundleRequest == null || !bundleRequest.IsDone || !bundleRequest.IsSucceeded)
            {
                return FakeRequest.Fail();
            }

            return FailAsset
                ? FakeRequest.Fail()
                : new FakeRequest { Priority = priority, AllResults = SubResults };
        }

        public IEngineRequest LoadAllImmediate(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
        {
            SyncAllCount++;
            if (bundleRequest == null || !bundleRequest.IsDone || !bundleRequest.IsSucceeded)
            {
                return FakeRequest.Fail();
            }

            return FailAsset
                ? FakeRequest.Fail()
                : new FakeRequest { Priority = priority, AllResults = SubResults, Result = MainResult };
        }
    }

    /// <summary>测试辅助：清单构造、包装配与帧推进。</summary>
    public static class LoadingTestKit
    {
        public static PackageManifest Manifest(string bundleName, params AssetSpec[] assets)
        {
            var entries = new AssetEntry[assets.Length];
            var addresses = new string[assets.Length];
            for (int i = 0; i < assets.Length; i++)
            {
                entries[i] = new AssetEntry(assets[i].Address, 0, assets[i].AssetName, Array.Empty<int>());
                addresses[i] = assets[i].Address;
            }

            var bundles = new[] { new BundleEntry(bundleName, "hash", 4L, addresses, new[] { "base" }) };
            var manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0", entries, bundles);
            manifest.BuildIndices();
            return manifest;
        }

        public static ResourcePackage Package(
            EPackageMode mode,
            PackageManifest manifest,
            FakeEngine engine,
            FakeFileAccess files,
            LoadingSettings settings = null,
            string packageName = "core",
            Func<double> timeProvider = null)
        {
            return new ResourcePackage(packageName, mode, manifest, files, files, engine,
                settings ?? new LoadingSettings(30.0, NextAsset.Utility.NextAssetSettings.Default),
                timeProvider);
        }

        /// <summary>推进若干帧。</summary>
        public static void Pump(ResourcePackage package, int frames = 2)
        {
            for (int i = 0; i < frames; i++)
            {
                package.Tick();
            }
        }
    }

    /// <summary>寻址键与包内加载名。</summary>
    public readonly struct AssetSpec
    {
        public AssetSpec(string address, string assetName)
        {
            Address = address;
            AssetName = assetName;
        }

        public string Address { get; }

        public string AssetName { get; }
    }
}
