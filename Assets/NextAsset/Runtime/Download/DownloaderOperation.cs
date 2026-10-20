using System;
using System.Collections.Generic;
using NextAsset.AsyncOperation;
using NextAsset.FileAccess;
using NextAsset.Manifest;

namespace NextAsset.Download
{
    /// <summary>
    /// 业务入口操作：批量提交、聚合进度、暂停、恢复与取消；可被协程、await 与同步等待消费。
    /// 构造任务集合（按标签或按资源）后不自动开始，由业务显式调用 <see cref="Begin"/>。
    /// </summary>
    public sealed class DownloaderOperation : AsyncOperationBase
    {
        private readonly DownloadSettings m_Settings;
        private readonly IDownloadBackend m_Backend;
        private readonly IFileAccess m_Writable;
        private readonly Func<double> m_TimeProvider;
        private readonly int m_RequesterPriority;
        private readonly string m_RequesterId;

        public DownloadStatistics Statistics { get; }

        public DownloadScheduler Scheduler { get; }

        public DownloadTaskRegistry Registry { get; }

        public IReadOnlyList<DownloadTask> Tasks => Registry.Tasks;

        public DownloaderOperation(
            DownloadSettings settings,
            IDownloadBackend backend,
            IFileAccess writable,
            Func<double> timeProvider = null,
            int requesterPriority = 0,
            string requesterId = "downloader")
        {
            m_Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            m_Backend = backend ?? throw new ArgumentNullException(nameof(backend));
            m_Writable = writable ?? throw new ArgumentNullException(nameof(writable));
            m_TimeProvider = timeProvider;
            m_RequesterPriority = requesterPriority;
            m_RequesterId = string.IsNullOrEmpty(requesterId) ? "downloader" : requesterId;
            Statistics = new DownloadStatistics();
            Scheduler = new DownloadScheduler(m_Settings, m_TimeProvider, Statistics);
            Registry = new DownloadTaskRegistry(m_Settings, m_Backend, m_Writable, m_TimeProvider, Statistics, Scheduler);
        }

        public DownloadTask Submit(DownloadRequest request, string requesterId, int priority)
        {
            return Registry.Acquire(request, string.IsNullOrEmpty(requesterId) ? m_RequesterId : requesterId, priority);
        }

        public bool Release(string bundleName, string requesterId)
        {
            return Registry.Release(bundleName, string.IsNullOrEmpty(requesterId) ? m_RequesterId : requesterId);
        }

        public void Pause(DownloadTask task)
        {
            Scheduler.Pause(task);
        }

        public void Resume(DownloadTask task)
        {
            Scheduler.Resume(task);
        }

        public void Cancel(DownloadTask task)
        {
            Scheduler.Cancel(task);
        }

        public void PauseAll()
        {
            for (int i = 0; i < Tasks.Count; i++)
            {
                Scheduler.Pause(Tasks[i]);
            }
        }

        public void ResumeAll()
        {
            for (int i = 0; i < Tasks.Count; i++)
            {
                Scheduler.Resume(Tasks[i]);
            }
        }

        public void CancelAll()
        {
            for (int i = 0; i < Tasks.Count; i++)
            {
                Scheduler.Cancel(Tasks[i]);
            }
        }

        /// <summary>开始推进：之后由 <see cref="Tick"/> 或全局操作系统驱动。</summary>
        public void Begin()
        {
            Start();
            if (IsDone)
            {
                return;
            }

            if (Tasks.Count == 0)
            {
                // 空任务集合没有可推进的工作，直接完成，避免调用方永久等待。
                SetProgress(1f);
                SetSucceeded();
            }
        }

        /// <summary>推进一帧调度并刷新聚合进度与完成状态。</summary>
        public void Tick()
        {
            Scheduler.Tick();
            EvaluateCompletion();
        }

        protected override void OnUpdate()
        {
            Tick();
        }

        /// <summary>按标签构造任务集合；只生成待启动任务，不开始传输。</summary>
        public static DownloaderOperation FromTags(
            PackageManifest manifest,
            string[] tags,
            RemoteService service,
            DownloadSettings settings,
            IDownloadBackend backend,
            IFileAccess writable,
            Func<double> timeProvider = null)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            if (service == null)
            {
                throw new ArgumentNullException(nameof(service));
            }

            var operation = new DownloaderOperation(settings, backend, writable, timeProvider);
            BundleEntry[] bundles = manifest.Bundles;
            for (int i = 0; i < bundles.Length; i++)
            {
                if (bundles[i] != null && MatchesTags(bundles[i].Tags, tags))
                {
                    operation.AddBundle(service, bundles[i], manifest.OutputNameStyle);
                }
            }

            return operation;
        }

        /// <summary>按资源寻址键构造任务集合（含依赖包）；只生成待启动任务，不开始传输。</summary>
        public static DownloaderOperation FromAssetAddresses(
            PackageManifest manifest,
            string[] addresses,
            RemoteService service,
            DownloadSettings settings,
            IDownloadBackend backend,
            IFileAccess writable,
            Func<double> timeProvider = null)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            if (service == null)
            {
                throw new ArgumentNullException(nameof(service));
            }

            var operation = new DownloaderOperation(settings, backend, writable, timeProvider);
            var included = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < addresses.Length; i++)
            {
                if (!manifest.TryGetAsset(addresses[i], out AssetEntry asset))
                {
                    continue;
                }

                AddBundleAndDependencies(manifest, service, operation, asset.BundleIndex, included);
            }

            return operation;
        }

        private static void AddBundleAndDependencies(
            PackageManifest manifest,
            RemoteService service,
            DownloaderOperation operation,
            int bundleIndex,
            HashSet<string> included)
        {
            if (bundleIndex < 0 || bundleIndex >= manifest.Bundles.Length)
            {
                return;
            }

            BundleEntry bundle = manifest.Bundles[bundleIndex];
            if (bundle != null && included.Add(bundle.BundleName))
            {
                operation.AddBundle(service, bundle, manifest.OutputNameStyle);
            }

            AssetEntry[] assets = manifest.Assets;
            for (int i = 0; i < assets.Length; i++)
            {
                if (assets[i] == null || assets[i].BundleIndex != bundleIndex)
                {
                    continue;
                }

                int[] dependencies = assets[i].DependencyBundleIndices;
                for (int d = 0; d < dependencies.Length; d++)
                {
                    AddBundleAndDependencies(manifest, service, operation, dependencies[d], included);
                }
            }
        }

        private void AddBundle(RemoteService service, BundleEntry bundle, EFileNameStyle style)
        {
            // 远端地址与落盘文件名都用清单派生的物理文件名，包名只作逻辑标识。
            string fileName = bundle.GetFileName(style);
            var request = new DownloadRequest(
                bundle.BundleName,
                fileName,
                service.GetBundleUrl(fileName),
                bundle.FileHash,
                bundle.FileCrc,
                bundle.FileSize);
            Submit(request, m_RequesterId, m_RequesterPriority);
        }

        private static bool MatchesTags(string[] tags, string[] wanted)
        {
            if (wanted == null || wanted.Length == 0)
            {
                return true;
            }

            for (int i = 0; i < tags.Length; i++)
            {
                for (int j = 0; j < wanted.Length; j++)
                {
                    if (string.Equals(tags[i], wanted[j], StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private void EvaluateCompletion()
        {
            if (IsDone)
            {
                return;
            }

            IReadOnlyList<DownloadTask> tasks = Tasks;
            if (tasks.Count == 0)
            {
                return;
            }

            for (int i = 0; i < tasks.Count; i++)
            {
                if (!tasks[i].IsTerminal)
                {
                    SetProgress(Statistics.Progress);
                    return;
                }
            }

            if (Statistics.FailedCount > 0)
            {
                SetFailed("下载失败：" + string.Join(",", Statistics.FailedBundles));
                return;
            }

            SetProgress(1f);
            SetSucceeded();
        }
    }
}
