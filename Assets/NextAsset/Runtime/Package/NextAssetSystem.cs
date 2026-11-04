using System;
using System.Collections.Generic;
using NextAsset.FileAccess;
using NextAsset.AsyncOperation;
using NextAsset.Manifest;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace NextAsset.Loading
{
    /// <summary>全局包注册表与驱动入口：宿主每帧调用 <see cref="Tick"/> 推进各包的加载准入、请求消费与延迟卸载。</summary>
    public static class NextAssetSystem
    {
        private static readonly Dictionary<string, ResourcePackage> s_Packages =
            new Dictionary<string, ResourcePackage>(StringComparer.Ordinal);

        /// <summary>
        /// 遍历用的复用缓冲区：Tick 与 DestroyAll 每帧调用，不能每次 new 一个列表。
        /// 复用它意味着这两个方法不可重入——它们本来就只在主线程的同一帧里被调用。
        /// </summary>
        private static readonly List<ResourcePackage> s_TickBuffer = new List<ResourcePackage>();

        private static bool s_AutoDriveActive;
        private static bool s_ManualMode;
        private static bool s_EditorTickRegistered;
        private static NextAssetSystemDriver s_Driver;

        public static int PackageCount => s_Packages.Count;

        /// <summary>
        /// 自动驱动是否已挂上：为真时宿主不需要再自己调 <see cref="Tick"/>。
        /// </summary>
        public static bool IsAutoDriveActive => s_AutoDriveActive;

        /// <summary>
        /// 注册自动驱动：编辑器编辑态挂接到编辑器更新循环，运行态创建隐藏常驻对象每帧推进。
        /// 幂等；手动驱动模式下不再生效。
        /// 同一驱动同时推进包队列与全局操作队列。
        /// </summary>
        public static void EnsureAutoDrive()
        {
            if (s_ManualMode) return;
#if UNITY_EDITOR
            if (s_AutoDriveActive && s_EditorTickRegistered && Application.isPlaying)
                TeardownAutoDrive();
#endif
            if (s_AutoDriveActive) return;
            s_AutoDriveActive = true;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                EditorApplication.update -= EditorTick;
                EditorApplication.update += EditorTick;
                s_EditorTickRegistered = true;
                return;
            }
#endif
            var host = new GameObject("NextAsset System Driver")
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            UnityEngine.Object.DontDestroyOnLoad(host);
            s_Driver = host.AddComponent<NextAssetSystemDriver>();
        }

        /// <summary>
        /// 手动驱动入口：首次调用即接管驱动（自动驱动被拆除且不再创建），随后推进一帧。
        /// 宿主自己每帧推帧时调它，避免与自动驱动双重推进。
        /// </summary>
        public static void ManualTick()
        {
            if (!s_ManualMode)
            {
                s_ManualMode = true;
                TeardownAutoDrive();
            }

            Tick();
        }

        /// <summary>重置自动驱动状态；供测试隔离与编辑器域重载使用。</summary>
        public static void ResetAutoDriveForTests()
        {
            TeardownAutoDrive();
            s_ManualMode = false;
        }

#if UNITY_EDITOR
        [InitializeOnLoadMethod]
        private static void EditorBootstrap()
        {
            EnsureAutoDrive();
        }
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void RuntimeBootstrap()
        {
            TeardownAutoDrive();
            s_ManualMode = false;
            EnsureAutoDrive();
        }

        private static void EditorTick()
        {
            if (!Application.isPlaying) Tick();
        }

        private static void TeardownAutoDrive()
        {
#if UNITY_EDITOR
            if (s_EditorTickRegistered)
            {
                EditorApplication.update -= EditorTick;
                s_EditorTickRegistered = false;
            }
#endif
            if (s_Driver != null)
            {
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(s_Driver.gameObject);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(s_Driver.gameObject);
                }

                s_Driver = null;
            }

            s_AutoDriveActive = false;
        }

        public static ResourcePackage GetPackage(string packageName)
        {
            if (string.IsNullOrEmpty(packageName))
            {
                return null;
            }

            return s_Packages.TryGetValue(packageName, out ResourcePackage package) ? package : null;
        }

        /// <summary>创建包；同一包名已存在时返回既有实例并返回假。</summary>
        public static bool TryCreatePackage(
            string packageName,
            EPackageMode mode,
            PackageManifest manifest,
            IFileAccess readOnly,
            IFileAccess writable,
            IAssetEngine engine,
            LoadingSettings settings,
            out ResourcePackage package,
            out string error,
            IBundleDecryptor bundleDecryptor = null,
            IBundlePayloadProvider payloadProvider = null,
            string remoteBaseUrl = null)
        {
            package = null;
            error = string.Empty;

            if (string.IsNullOrEmpty(packageName))
            {
                error = "包名不得为空";
                return false;
            }

            if (s_Packages.TryGetValue(packageName, out ResourcePackage existing))
            {
                package = existing;
                return false;
            }

            package = new ResourcePackage(
                packageName, mode, manifest, readOnly, writable, engine, settings, null, bundleDecryptor, payloadProvider, remoteBaseUrl);
            s_Packages[packageName] = package;
            return true;
        }

        /// <summary>创建包；同一包名已存在时返回既有实例。</summary>
        public static ResourcePackage CreatePackage(
            string packageName,
            EPackageMode mode,
            PackageManifest manifest,
            IFileAccess readOnly,
            IFileAccess writable,
            IAssetEngine engine,
            LoadingSettings settings,
            IBundleDecryptor bundleDecryptor = null,
            IBundlePayloadProvider payloadProvider = null,
            string remoteBaseUrl = null)
        {
            TryCreatePackage(packageName, mode, manifest, readOnly, writable, engine, settings,
                out ResourcePackage package, out _, bundleDecryptor, payloadProvider, remoteBaseUrl);
            return package;
        }

        public static bool DestroyPackage(string packageName)
        {
            if (string.IsNullOrEmpty(packageName) || !s_Packages.TryGetValue(packageName, out ResourcePackage package))
            {
                return false;
            }

            package.Destroy();
            s_Packages.Remove(packageName);
            return true;
        }

        public static void DestroyAll()
        {
            var packages = new List<ResourcePackage>(s_Packages.Values);
            s_Packages.Clear();
            foreach (var package in packages) package.Destroy();
        }

        public static void Tick()
        {
            CopyPackagesToBuffer();
            for (int i = 0; i < s_TickBuffer.Count; i++)
            {
                s_TickBuffer[i].Tick();
            }

            s_TickBuffer.Clear();
            AsyncOperationSystem.TickScheduler();
        }

        /// <summary>
        /// 把当前包复制到复用缓冲区：Tick 过程中包可能被销毁（回调里 Destroy),
        /// 直接遍历字典会在修改时抛异常，因此先快照——但快照本身不能每帧分配。
        /// </summary>
        private static void CopyPackagesToBuffer()
        {
            s_TickBuffer.Clear();
            foreach (ResourcePackage package in s_Packages.Values)
            {
                s_TickBuffer.Add(package);
            }
        }
    }

    /// <summary>自动驱动宿主：隐藏常驻对象，每帧推进全部已注册包。</summary>
    internal sealed class NextAssetSystemDriver : MonoBehaviour
    {
        private void Update()
        {
            NextAssetSystem.Tick();
        }
    }
}
