using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NextAsset.FileAccess;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NextAsset.Loading.Smoke
{
    /// <summary>
    /// 自动驱动契约：宿主不推帧，注册在系统里的包也必须能推进到完成。
    /// <para>
    /// 缺这条线时，任何「取句柄 → await / 轮询 IsDone」的调用都会永久停在 Running——
    /// 封裝层正是这种写法，所以这条线是能否替换的前置条件，而不是可选便利。
    /// </para>
    /// </summary>
    public sealed class AutoDriveTests
    {
        private sealed class MemAccess : IFileAccess
        {
            private readonly Dictionary<string, byte[]> m_Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            public void Add(string path, byte[] data)
            {
                m_Files[path] = data;
            }

            public bool Exists(string path) => m_Files.ContainsKey(path);

            public FileAccessResult<byte[]> ReadAllBytes(string path)
            {
                return m_Files.TryGetValue(path, out byte[] data)
                    ? FileAccessResult<byte[]>.Ok(data)
                    : FileAccessResult<byte[]>.Fail("missing " + path);
            }

            public FileAccessResult<Stream> OpenRead(string path)
            {
                return m_Files.TryGetValue(path, out byte[] data)
                    ? FileAccessResult<Stream>.Ok(new MemoryStream(data, false))
                    : FileAccessResult<Stream>.Fail("missing " + path);
            }

            public FileAccessResult WriteAllBytes(string path, byte[] data)
            {
                m_Files[path] = data;
                return FileAccessResult.Ok;
            }

            public FileAccessResult Delete(string path)
            {
                m_Files.Remove(path);
                return FileAccessResult.Ok;
            }

            public IReadOnlyList<string> ListFiles(string path) => new List<string>(m_Files.Keys);

            public FileAccessResult<long> GetSize(string path)
            {
                return m_Files.TryGetValue(path, out byte[] data)
                    ? FileAccessResult<long>.Ok(data.LongLength)
                    : FileAccessResult<long>.Fail("missing " + path);
            }
        }

        private sealed class DoneEngine : IAssetEngine
        {
            public UnityEngine.Object MainResult;

            public bool TryResolveLoadName(string address, string assetPath, out string loadName)
            {
                loadName = assetPath;
                return !string.IsNullOrEmpty(assetPath);
            }

            public IEngineRequest CreateBundle(string bundleName, byte[] data, int priority)
            {
                return new Done(null, true);
            }

        public IEngineRequest CreateBundleFromPath(string bundleName, string physicalPath, int priority)
        {
            return CreateBundle(bundleName, new byte[0], priority);
        }

            public IEngineRequest LoadAsset(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
            {
                return new Done(MainResult, bundleRequest != null);
            }

            public IEngineRequest LoadSubAssets(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
            {
                return new Done(MainResult, bundleRequest != null);
            }

            public IEngineRequest LoadAll(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
            {
                return new Done(MainResult, bundleRequest != null);
            }

            public IEngineRequest LoadScene(string scenePath, UnityEngine.SceneManagement.LoadSceneMode mode, int priority)
            {
                return new Done(null, true);
            }

            public void UnloadScene(UnityEngine.SceneManagement.Scene scene)
            {
            }

            public void UnloadBundle(IEngineRequest bundleRequest)
            {
            }

            private sealed class Done : IEngineRequest
            {
                private readonly bool m_Succeeded;

                public Done(UnityEngine.Object result, bool succeeded)
                {
                    Result = result;
                    m_Succeeded = succeeded;
                }

                public int Priority { get; set; }

                public bool IsDone => true;

                public bool IsSucceeded => m_Succeeded;

                public string Error => m_Succeeded ? string.Empty : "替身失败";

                public float Progress => m_Succeeded ? 1f : 0f;

                public AssetBundle Bundle => null;

                public UnityEngine.Object Result { get; }

                public UnityEngine.Object[] AllResults => Array.Empty<UnityEngine.Object>();

                public UnityEngine.SceneManagement.Scene Scene => default;

                public UnityEngine.AsyncOperation NativeOperation => null;

                public bool AllowSceneActivation
                {
                    set { }
                }
            }
        }

        [TearDown]
        public void TearDown()
        {
            NextAssetSystem.DestroyAll();
        }

        // 核心判据：注册进系统后不手动 Tick，句柄也必须在若干帧内完成。
        [UnityTest]
        public IEnumerator RegisteredPackage_CompletesWithoutManualTick()
        {
            var files = new MemAccess();
            files.Add("core.bundle", new byte[] { 1, 2, 3, 4 });
            var engine = new DoneEngine { MainResult = new GameObject("auto-drive") };

            var entries = new[] { new AssetEntry("ui/button", 0, "button.prefab", "assets/ui/button.prefab", new int[0]) };
            var bundles = new[] { new BundleEntry("core.bundle", "h", 4L, new[] { "ui/button" }, new[] { "base" }) };
            var manifest = new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", entries, bundles);
            manifest.BuildIndices();

            ResourcePackage package = NextAssetSystem.CreatePackage(
                "auto-drive", EPackageMode.Offline, manifest, files, null, engine, LoadingSettings.Default);
            Assert.IsNotNull(package);

            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);

            // 只让引擎帧推进，绝不调用 NextAssetSystem.Tick() / package.Tick()。
            for (int frame = 0; frame < 10 && !handle.IsDone; frame++)
            {
                yield return null;
            }

            Assert.IsTrue(handle.IsDone, "宿主不推帧时句柄永久停在 Running：自动驱动那条线没有接上");
            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            handle.Release();
        }

        // 自动驱动必须可关闭：手动驱动模式与测试隔离都要求它不残留。
        [UnityTest]
        public IEnumerator EnsureAutoDrive_IsIdempotent()
        {
            NextAssetSystem.EnsureAutoDrive();
            NextAssetSystem.EnsureAutoDrive();

            Assert.IsTrue(NextAssetSystem.IsAutoDriveActive);
            yield return null;
        }
    }
}
