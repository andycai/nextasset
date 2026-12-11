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
        private static bool s_TickWarned;
        private static NextAssetSystemDriver s_Driver;

        public static int PackageCount => s_Packages.Count;

        /// <summary>
        /// 已注册包名的快照（编辑器工具与调试器用）。返回新列表，调用者可自由遍历；
        /// 不暴露内部字典，避免外部代码改到注册表。
        /// </summary>
        public static IReadOnlyList<string> RegisteredPackageNames
        {
            get
            {
                var names = new List<string>(s_Packages.Count);
                foreach (KeyValuePair<string, ResourcePackage> pair in s_Packages)
                {
                    names.Add(pair.Key);
                }

                return names;
            }
        }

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
            s_TickWarned = false;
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
            EnsureAutoDrive();
        }

        /// <summary>
        /// 新一次播放会话的静态态清理。
        /// <para>
        /// 必须在 <see cref="RuntimeInitializeLoadType.SubsystemRegistration"/>（早于任何 Awake）做，
        /// 而不是在 AfterSceneLoad 里顺手清零：宿主可能在 Awake 里就 ManualTick() 接管节拍，
        /// 而 AfterSceneLoad 晚于 Awake——在那里清 <c>s_ManualMode</c> 会把接管静默撤销，
        /// 于是自动驱动又挂上，宿主随后每帧调 Tick() 就变成同帧推两次，还会背一条「重复调用」的锅。
        /// 关掉域重载反复进播放模式时，静态字段会跨会话残留，所以这一步不能省。
        /// </para>
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForNewPlaySession()
        {
            TeardownAutoDrive();
            s_ManualMode = false;
            s_TickWarned = false;
        }

        private static void EditorTick()
        {
            if (!Application.isPlaying) DriverTick();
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
            string remoteBaseUrl = null,
            string[] remoteBaseUrls = null)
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
                packageName, mode, manifest, readOnly, writable, engine, settings, null, bundleDecryptor, payloadProvider, remoteBaseUrl,
                remoteBaseUrls);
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
            string remoteBaseUrl = null,
            string[] remoteBaseUrls = null)
        {
            TryCreatePackage(packageName, mode, manifest, readOnly, writable, engine, settings,
                out ResourcePackage package, out _, bundleDecryptor, payloadProvider, remoteBaseUrl, remoteBaseUrls);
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

        /// <summary>
        /// 推进全部包与全局操作队列。
        /// <para>
        /// 默认不需要调用：自动驱动在编辑器编辑态挂 <c>EditorApplication.update</c>、运行态创建隐藏常驻对象，
        /// 已经每帧调它。宿主自己再调一次就是同帧推进两次（准入翻倍、延迟卸载提前），
        /// 所以这里只警告一次而不是静默生效。要接管节拍请调 <see cref="ManualTick"/>，它会拆掉自动驱动。
        /// </para>
        /// </summary>
        public static void Tick()
        {
            if (s_AutoDriveActive && !s_TickWarned)
            {
                s_TickWarned = true;
                UnityEngine.Debug.LogWarning(
                    "[NextAsset] 自动驱动已生效，宿主又调了 Tick()：同一帧会推进两次。"
                    + "要自己控节拍请改用 ManualTick()（它会拆掉自动驱动）。");
            }

            TickCore();
        }

        /// <summary>自动驱动与手动驱动共用的推进实现；两条路都不该再走一次警告判定。</summary>
        private static void TickCore()
        {
            // 诊断采样通道按需安装：编辑模式没有 PlayerConnection，安装会被自身跳过。
            NextAsset.Diagnostics.DiagnosticRelay.EnsureInstalled();
            CopyPackagesToBuffer();
            for (int i = 0; i < s_TickBuffer.Count; i++)
            {
                s_TickBuffer[i].Tick();
            }

            s_TickBuffer.Clear();
            AsyncOperationSystem.TickScheduler();
        }

        /// <summary>自动驱动自己的推进入口：绕过「宿主重复 Tick」的警告，因为这一条不算重复。</summary>
        internal static void DriverTick()
        {
            TickCore();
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
            NextAssetSystem.DriverTick();
        }
    }
}
