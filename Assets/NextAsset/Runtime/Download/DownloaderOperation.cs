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
                ReportProgress(1f);
                SetSucceeded();
                ReportCompleted();
            }
        }

        /// <summary>
        /// 归档已终结的任务：从任务表与调度表移除历史条目，统计仍保留（失败清单可查）。
        /// 长会话里每次热更都会积一批任务，调用方在更新结束后调一次即可。
        /// </summary>
        public int ArchiveCompleted()
        {
            int archived = Registry.ArchiveTerminal();
            Scheduler.PruneTerminal();
            return archived;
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

        /// <summary>
        /// 本次要下载的字节数（清单记录的大小之和）。按差异计划构造时为「实际还缺的字节」，
        /// 供更新界面在开始前给出准确的下载量；未按计划构造时等于全部选中条目的清单大小。
        /// </summary>
        public long TotalDownloadBytes { get; private set; }

        /// <summary>按差异计划跳过（本地已是最新）的包数量。</summary>
        public int SkippedCount { get; private set; }

        /// <summary>本次要下载的包个数；按差异计划构造时为实际还缺的条目数。</summary>
        public int TotalDownloadCount => Tasks.Count;

        /// <summary>聚合进度变化（0 到 1，只升不降）。调用方据此画进度条，无需每帧轮询。</summary>
        public event Action<float> ProgressChanged;

        /// <summary>下载失败：携带原因。成功路径不会触发它。</summary>
        public event Action<string> ErrorReported;

        /// <summary>全部任务成功完成。</summary>
        public event Action Completed;

        /// <summary>上一次上报的进度：用于「只升不降」与去重，避免每帧都发一遍。</summary>
        private float m_LastReportedProgress = -1f;
        private bool m_CompletionReported;
        private bool m_ErrorReported;

        /// <summary>
        /// 按标签构造任务集合；只生成待启动任务，不开始传输。
        /// </summary>
        /// <param name="skipUpToDate">
        /// 为真时与本地已有文件比对（存在且大小一致即跳过）。默认关闭，保持「每次都全量下载」的旧语义；
        /// 打开后首次更新只下真正缺失或大小不符的包。
        /// </param>
        /// <param name="forceAll">为真时忽略本地比对，强制下载全部选中条目。</param>
        public static DownloaderOperation FromTags(
            PackageManifest manifest,
            string[] tags,
            RemoteService service,
            DownloadSettings settings,
            IDownloadBackend backend,
            IFileAccess writable,
            Func<double> timeProvider = null,
            bool skipUpToDate = false,
            bool forceAll = false)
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
            if (skipUpToDate || forceAll)
            {
                IReadOnlyList<DownloadPlanEntry> plan = DownloadPlan.ForTags(manifest, tags, writable, forceAll);
                operation.TotalDownloadBytes = DownloadPlan.TotalSize(plan);
                operation.SkippedCount = forceAll ? 0 : CountSkippable(manifest, tags, writable);
                for (int i = 0; i < plan.Count; i++)
                {
                    operation.AddBundle(service, plan[i].Bundle, manifest.OutputNameStyle);
                }

                return operation;
            }

            var bundles = manifest.Bundles;
            for (int i = 0; i < bundles.Count; i++)
            {
                if (bundles[i] != null && MatchesTags(bundles[i].Tags, tags))
                {
                    operation.AddBundle(service, bundles[i], manifest.OutputNameStyle);
                    operation.TotalDownloadBytes += bundles[i].FileSize > 0 ? bundles[i].FileSize : 0;
                }
            }

            return operation;
        }

        /// <summary>按资源寻址键构造任务集合（含依赖包）；只生成待启动任务，不开始传输。</summary>
        /// <param name="skipUpToDate">为真时跳过本地已存在且大小一致的包；默认关闭。</param>
        /// <param name="forceAll">为真时忽略本地比对。</param>
        public static DownloaderOperation FromAssetAddresses(
            PackageManifest manifest,
            string[] addresses,
            RemoteService service,
            DownloadSettings settings,
            IDownloadBackend backend,
            IFileAccess writable,
            Func<double> timeProvider = null,
            bool skipUpToDate = false,
            bool forceAll = false)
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
            if (skipUpToDate || forceAll)
            {
                IReadOnlyList<DownloadPlanEntry> plan = DownloadPlan.ForAssetAddresses(manifest, addresses, writable, forceAll);
                operation.TotalDownloadBytes = DownloadPlan.TotalSize(plan);
                for (int i = 0; i < plan.Count; i++)
                {
                    operation.AddBundle(service, plan[i].Bundle, manifest.OutputNameStyle);
                }

                return operation;
            }

            for (int i = 0; i < addresses.Length; i++)
            {
                if (!manifest.TryGetAsset(addresses[i], out AssetEntry asset))
                {
                    continue;
                }

                AddBundleAndDependencies(manifest, service, operation, asset.BundleIndex, included);
            }

            for (int i = 0; i < operation.Tasks.Count; i++)
            {
                operation.TotalDownloadBytes += operation.Tasks[i].TotalBytes > 0 ? operation.Tasks[i].TotalBytes : 0;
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
            if (bundleIndex < 0 || bundleIndex >= manifest.Bundles.Count)
            {
                return;
            }

            BundleEntry bundle = manifest.Bundles[bundleIndex];
            if (bundle != null && included.Add(bundle.BundleName))
            {
                operation.AddBundle(service, bundle, manifest.OutputNameStyle);
            }

            var assets = manifest.Assets;
            for (int i = 0; i < assets.Count; i++)
            {
                if (assets[i] == null || assets[i].BundleIndex != bundleIndex)
                {
                    continue;
                }

                var dependencies = assets[i].DependencyBundleIndices;
                for (int d = 0; d < dependencies.Count; d++)
                {
                    AddBundleAndDependencies(manifest, service, operation, dependencies[d], included);
                }
            }
        }

        private void AddBundle(RemoteService service, BundleEntry bundle, EFileNameStyle style)
        {
            // 远端地址与落盘文件名都用清单派生的物理文件名，包名只作逻辑标识。
            string fileName = bundle.GetFileName(style);
            // 地址列表按尝试次数轮转：主地址不可用时，重试自动换到下一个地址。
            var request = new DownloadRequest(
                bundle.BundleName,
                fileName,
                service.GetBundleUrls(fileName),
                bundle.FileHash,
                bundle.FileCrc,
                bundle.FileSize);
            Submit(request, m_RequesterId, m_RequesterPriority);
        }

        /// <summary>统计会被跳过的条目数：用于把「已是最新」与「漏包」区分开。</summary>
        private static int CountSkippable(PackageManifest manifest, string[] tags, IFileAccess local)
        {
            if (local == null)
            {
                return 0;
            }

            int skipped = 0;
            var bundles = manifest.Bundles;
            for (int i = 0; i < bundles.Count; i++)
            {
                BundleEntry bundle = bundles[i];
                if (bundle == null || !MatchesTags(bundle.Tags, tags) || bundle.FileSize <= 0)
                {
                    continue;
                }

                string fileName = bundle.GetFileName(manifest.OutputNameStyle);
                if (local.Exists(fileName))
                {
                    FileAccessResult<long> size = local.GetSize(fileName);
                    if (size.Success && size.Value == bundle.FileSize)
                    {
                        skipped++;
                    }
                }
            }

            return skipped;
        }

        private static bool MatchesTags(IReadOnlyList<string> tags, string[] wanted)
        {
            if (wanted == null || wanted.Length == 0)
            {
                return true;
            }

            for (int i = 0; i < tags.Count; i++)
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
                    float running = Statistics.Progress;
                    SetProgress(running);
                    ReportProgress(running);
                    return;
                }
            }

            if (Statistics.FailedCount > 0)
            {
                string error = "下载失败：" + string.Join(",", Statistics.FailedBundles);
                SetFailed(error);
                ReportError(error);
                return;
            }

            SetProgress(1f);
            ReportProgress(1f);
            SetSucceeded();
            ReportCompleted();
        }

        /// <summary>上报进度：只在数值上升时触发，保证对外序列单调不减且不重复。</summary>
        private void ReportProgress(float value)
        {
            if (value <= m_LastReportedProgress)
            {
                return;
            }

            m_LastReportedProgress = value;
            ProgressChanged?.Invoke(value);
        }

        private void ReportError(string error)
        {
            if (m_ErrorReported)
            {
                return;
            }

            m_ErrorReported = true;
            ErrorReported?.Invoke(string.IsNullOrEmpty(error) ? "下载失败" : error);
        }

        private void ReportCompleted()
        {
            if (m_CompletionReported)
            {
                return;
            }

            m_CompletionReported = true;
            Completed?.Invoke();
        }
    }
}
