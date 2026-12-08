using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using NextAsset.FileAccess;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NextAsset.Loading.Smoke
{
    /// <summary>PlayMode 冒烟：编辑器模拟、离线模式、子资源、场景激活与卸载。</summary>
    public sealed class LoadingSmokeTests
    {
        private sealed class MemAccess : IFileAccess
        {
            private readonly Dictionary<string, byte[]> m_Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            public int ReadCount { get; private set; }

            public void Add(string path, byte[] data)
            {
                m_Files[path] = data;
            }

            public bool Exists(string path) => m_Files.ContainsKey(path);

            public FileAccessResult<byte[]> ReadAllBytes(string path)
            {
                if (!m_Files.TryGetValue(path, out byte[] data))
                {
                    return FileAccessResult<byte[]>.Fail("missing " + path);
                }

                ReadCount++;
                return FileAccessResult<byte[]>.Ok(data);
            }

            public FileAccessResult<Stream> OpenRead(string path)
            {
                if (!m_Files.TryGetValue(path, out byte[] data))
                {
                    return FileAccessResult<Stream>.Fail("missing " + path);
                }

                ReadCount++;
                return FileAccessResult<Stream>.Ok(new MemoryStream(data, false));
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

            public IReadOnlyList<string> ListFiles(string path) => new List<string>();

            public FileAccessResult<long> GetSize(string path) => FileAccessResult<long>.Fail("unsupported");
        }

        private sealed class PMRequest : IEngineRequest
        {
            public int Priority { get; set; }

            public bool IsDone => true;

            public bool IsSucceeded { get; set; } = true;

            public string Error => IsSucceeded ? string.Empty : "失败";

            public float Progress => 1f;

            public AssetBundle Bundle => null;

            public UnityEngine.Object Result { get; set; }

            public UnityEngine.Object[] AllResults { get; set; } = Array.Empty<UnityEngine.Object>();

            public Scene Scene => default;

            public UnityEngine.AsyncOperation NativeOperation => null;

            public bool AllowSceneActivation { get; set; }
        }

        private sealed class PMEngine : IAssetEngine
        {
            public readonly List<int> ScenePriorities = new List<int>();

            public UnityEngine.Object MainResult { get; set; }

            public UnityEngine.Object[] SubResults { get; set; } = Array.Empty<UnityEngine.Object>();

            public bool TryResolveLoadName(string address, string assetName, out string loadName)
            {
                loadName = assetName;
                return !string.IsNullOrEmpty(assetName);
            }

            public IEngineRequest CreateBundle(string bundleName, byte[] data, int priority)
            {
                return new PMRequest { Priority = priority };
            }

        public IEngineRequest CreateBundleFromPath(string bundleName, string physicalPath, int priority)
        {
            return CreateBundle(bundleName, new byte[0], priority);
        }

            public IEngineRequest LoadAsset(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
            {
                return bundleRequest == null ? (IEngineRequest)new PMRequest { IsSucceeded = false } : new PMRequest { Priority = priority, Result = MainResult };
            }

            public IEngineRequest LoadSubAssets(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
            {
                return bundleRequest == null ? (IEngineRequest)new PMRequest { IsSucceeded = false } : new PMRequest { Priority = priority, AllResults = SubResults };
            }

            public IEngineRequest LoadAll(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)
            {
                return bundleRequest == null ? (IEngineRequest)new PMRequest { IsSucceeded = false } : new PMRequest { Priority = priority, AllResults = SubResults };
            }

            public void UnloadBundle(IEngineRequest bundleRequest)
            {
            }

            public IEngineRequest LoadScene(string scenePath, LoadSceneMode mode, int priority)
            {
                ScenePriorities.Add(priority);
                return new PMRequest { Priority = priority };
            }

            public void UnloadScene(Scene scene)
            {
            }
        }

        private static PackageManifest Manifest(string bundleName, string address, string assetName)
        {
            var entries = new[] { new AssetEntry(address, 0, assetName, Array.Empty<int>()) };
            var bundles = new[] { new BundleEntry(bundleName, "h", 4L, new[] { address }, new[] { "base" }) };
            var manifest = new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", entries, bundles);
            manifest.BuildIndices();
            return manifest;
        }

        private static void Pump(ResourcePackage package, int frames = 2)
        {
            for (int i = 0; i < frames; i++)
            {
                package.Tick();
            }
        }

        // AC-16：编辑器模拟模式下按寻址键加载成功，且不产生也不读取任何包体文件。
        [UnityTest]
        public IEnumerator AC16_EditorSimulation_LoadsWithoutBundleFiles()
        {
            PackageManifest manifest = Manifest("core.bundle", "assets/readme", "Assets/Readme.asset");
            var package = new ResourcePackage("core", EPackageMode.EditorSimulation, manifest,
                null, null, null, LoadingSettings.Default);
            AssetHandle handle = package.LoadAssetAsync("assets/readme", null, 100);
            Pump(package);

            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.IsNotNull(handle.Asset);
            Assert.AreEqual(0, package.Cache.DiskReadCount, "编辑器模拟不产生也不读取包体文件");
            yield return null;
        }

        // AC-17：离线模式下从随包内置来源加载成功，不访问网络。
        [UnityTest]
        public IEnumerator AC17_Offline_LoadsFromBuiltinSource()
        {
            var files = new MemAccess();
            files.Add("core.bundle", new byte[] { 5, 5, 5, 5 });
            var engine = new PMEngine { MainResult = new GameObject("AC17") };
            PackageManifest manifest = Manifest("core.bundle", "ui/button", "Assets/UI/Button.prefab");
            var package = new ResourcePackage("core", EPackageMode.Offline, manifest,
                files, null, engine, LoadingSettings.Default);
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);
            Pump(package);

            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.IsNotNull(handle.Asset);
            Assert.GreaterOrEqual(files.ReadCount, 1, "离线模式从内置来源读取包体");
            yield return null;
        }

        // AC-8：子资源句柄返回的数量与实际包含的子资源数量一致。
        [UnityTest]
        public IEnumerator AC8_SubAssets_CountMatches()
        {
            var files = new MemAccess();
            files.Add("core.bundle", new byte[] { 7, 7, 7, 7 });
            var a = ScriptableObject.CreateInstance<ScriptableObject>();
            var b = ScriptableObject.CreateInstance<ScriptableObject>();
            var c = ScriptableObject.CreateInstance<ScriptableObject>();
            var engine = new PMEngine { SubResults = new UnityEngine.Object[] { a, b, c } };
            PackageManifest manifest = Manifest("core.bundle", "ui/atlas", "Assets/UI/Atlas.png");
            var package = new ResourcePackage("core", EPackageMode.Online, manifest,
                files, files, engine, LoadingSettings.Default);
            SubAssetsHandle handle = package.LoadSubAssetsAsync("ui/atlas", null, 100);
            Pump(package);

            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.AreEqual(3, handle.Count);
            Assert.IsTrue(handle.TryGetSubAssets(out UnityEngine.Object[] assets));
            Assert.AreEqual(3, assets.Length);
            UnityEngine.Object.DestroyImmediate(a);
            UnityEngine.Object.DestroyImmediate(b);
            UnityEngine.Object.DestroyImmediate(c);
            yield return null;
        }

        // AC-9 / AC-10：延迟激活在明确允许前不激活；卸载后句柄失效。
        [UnityTest]
        public IEnumerator AC9_AC10_Scene_DeferredActivationAndUnload()
        {
            var files = new MemAccess();
            files.Add("scene.bundle", new byte[] { 3, 3, 3, 3 });
            var engine = new PMEngine();
            PackageManifest manifest = Manifest("scene.bundle", "scenes/main", "Assets/Scenes/Main.unity");
            var package = new ResourcePackage("core", EPackageMode.Online, manifest,
                files, files, engine, LoadingSettings.Default);

            SceneHandle handle = package.LoadSceneAsync("scenes/main", LoadSceneMode.Additive, false, 100);
            Pump(package);
            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.IsFalse(handle.IsActivated, "调用方明确允许前不得进入激活状态");

            handle.AllowActivation();
            Assert.IsTrue(handle.IsActivated, "允许后进入激活状态");

            Assert.AreEqual(100, engine.ScenePriorities[0], "场景加载优先级等于传入值");

            handle.Unload();
            Assert.IsFalse(handle.IsValid);
            Assert.IsFalse(handle.TryGetScene(out Scene scene));
            Assert.IsFalse(scene.IsValid());
            yield return null;
        }
    }
}
