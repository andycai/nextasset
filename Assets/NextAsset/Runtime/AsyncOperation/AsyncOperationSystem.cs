using System;
using NextAsset.Utility;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace NextAsset.AsyncOperation
{
    /// <summary>
    /// 全局操作系统：操作注册入口、默认调度器、自动驱动注册与手动驱动入口。
    /// 自动驱动与手动驱动互斥：业务先调用手动驱动入口后，自动驱动不再创建。
    /// <para>
    /// 宿主需要同时推进两条驱动线，二者互不替代：
    /// 1）本系统（<see cref="Tick"/> / <see cref="ManualTick"/>）：只驱动提交到全局调度器的操作，
    ///    例如 <c>AssetHandle.InstantiateAsync</c>、包级清理与回收；
    /// 2）<c>NextAssetSystem.Tick</c>：驱动每个资源包自己的加载准入、请求消费与延迟卸载。
    /// 只推进一条会导致另一条上的操作永远不完成——下载器（<c>DownloaderOperation</c>）属于后者，
    /// 它的 <c>Begin()</c> 之后必须由宿主每帧调用包或下载器自己的 <c>Tick</c>。
    /// </para>
    /// </summary>
    public static class AsyncOperationSystem
    {
        private static PriorityScheduler s_Scheduler;
        private static bool s_ManualMode;
        private static bool s_AutoDriveActive;
        private static bool s_EditorTickRegistered;
        private static AsyncOperationDriver s_Driver;

        public static NextAssetSettings Settings { get; set; } = NextAssetSettings.Default;

        public static PriorityScheduler Scheduler
        {
            get { return s_Scheduler ?? (s_Scheduler = new PriorityScheduler(Settings)); }
        }

        public static bool IsAutoDriveActive => s_AutoDriveActive;

        public static int PendingCount => Scheduler.PendingCount;

        public static int RunningCount => Scheduler.RunningCount;

        public static void Submit(AsyncOperationBase operation, string workKey = null)
        {
            Scheduler.Submit(operation, workKey);
        }

        /// <summary>
        /// 注册自动驱动：编辑器编辑态挂接编辑器更新循环；运行态创建隐藏常驻驱动对象每帧推进。
        /// 手动驱动被启用后本入口不再生效。
        /// </summary>
        public static void EnsureAutoDrive()
        {
            if (s_ManualMode || s_AutoDriveActive)
            {
                return;
            }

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
            var host = new GameObject("NextAsset AsyncOperation Driver")
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            s_Driver = host.AddComponent<AsyncOperationDriver>();
        }

        /// <summary>手动驱动入口：首次调用即接管驱动（自动驱动被拆除且不再创建），随后推进一帧。</summary>
        public static void ManualTick()
        {
            if (!s_ManualMode)
            {
                s_ManualMode = true;
                TeardownAutoDrive();
            }

            Tick();
        }

        public static void Tick()
        {
            Scheduler.Tick();
        }

        /// <summary>重置全部系统状态（调度器、驱动与互斥标记）；供测试隔离使用。</summary>
        public static void ResetForTests()
        {
            TeardownAutoDrive();
            s_ManualMode = false;
            s_Scheduler = null;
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
            EnsureAutoDrive();
        }

        private static void EditorTick()
        {
            Tick();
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
                DestroyDriver();
                s_Driver = null;
            }

            s_AutoDriveActive = false;
        }

        private static void DestroyDriver()
        {
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(s_Driver.gameObject);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(s_Driver.gameObject);
            }
        }
    }

    /// <summary>自动驱动宿主：隐藏常驻对象，每帧推进操作系统。</summary>
    internal sealed class AsyncOperationDriver : MonoBehaviour
    {
        private void Update()
        {
            AsyncOperationSystem.Tick();
        }
    }
}
