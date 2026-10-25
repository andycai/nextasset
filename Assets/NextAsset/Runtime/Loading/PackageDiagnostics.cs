using System.Collections.Generic;
using System.Text;
using NextAsset.Manifest;

namespace NextAsset.Loading
{
    /// <summary>单个包加载器的诊断视图。</summary>
    public sealed class BundleDump
    {
        public string BundleName;

        public string FileName;

        public int ProviderCount;

        public int EffectivePriority;

        public bool IsLoaded;

        public bool IsFailed;

        public string Error = string.Empty;
    }

    /// <summary>下载任务的诊断视图。</summary>
    public sealed class DownloadDump
    {
        public string BundleName;

        public string State;

        public long DownloadedBytes;

        public long TotalBytes;

        public int RequesterCount;

        public string Error = string.Empty;
    }

    /// <summary>
    /// 状态转储：把「现在到底加载了什么、卡在哪、为什么失败」变成一段可粘贴的文本。
    /// <para>
    /// 线上排障目前只能看到单个 `Error` 字符串，无法回答「这个包体为什么没释放」「下载卡在哪个包」。
    /// 转储刻意不含本地绝对路径与用户目录：它会被贴进工单与聊天记录。
    /// </para>
    /// </summary>
    public static class PackageDiagnostics
    {
        /// <summary>转储一个包的当前状态；failuresOnly 为真时只列出失败的包体。</summary>
        public static string Dump(ResourcePackage package, bool failuresOnly = false)
        {
            var builder = new StringBuilder(512);
            if (package == null)
            {
                builder.AppendLine("package: <null>");
                return builder.ToString();
            }

            builder.Append("package: ").Append(package.PackageName)
                .Append(" mode=").Append(package.Mode)
                .Append(" providers=").Append(package.ProviderCount)
                .AppendLine();

            if (package.Manifest != null)
            {
                builder.Append("manifest: version=").Append(package.Manifest.PackageVersion)
                    .Append(" format=").Append(package.Manifest.FormatVersion)
                    .Append(" assets=").Append(package.Manifest.Assets.Length)
                    .Append(" bundles=").Append(package.Manifest.Bundles.Length)
                    .AppendLine();
            }
            else
            {
                builder.AppendLine("manifest: <none>");
            }

            builder.Append("scheduler: pending=").Append(package.Scheduler.PendingCount)
                .Append(" running=").Append(package.Scheduler.RunningCount)
                .AppendLine();

            IReadOnlyList<BundleLoader> loaders = package.Cache.Loaders;
            int listed = 0;
            for (int i = 0; i < loaders.Count; i++)
            {
                BundleDump dump = Describe(loaders[i]);
                if (failuresOnly && !dump.IsFailed)
                {
                    continue;
                }

                builder.Append("bundle: ").Append(dump.BundleName)
                    .Append(" file=").Append(dump.FileName)
                    .Append(" providers=").Append(dump.ProviderCount)
                    .Append(" priority=").Append(dump.EffectivePriority)
                    .Append(" loaded=").Append(dump.IsLoaded)
                    .Append(" failed=").Append(dump.IsFailed);

                if (!string.IsNullOrEmpty(dump.Error))
                {
                    builder.Append(" error=").Append(dump.Error);
                }

                builder.AppendLine();
                listed++;
            }

            builder.Append("bundles listed: ").Append(listed).Append('/').Append(loaders.Count).AppendLine();
            return builder.ToString();
        }

        /// <summary>转储下载器状态（含每个任务的字节进度与错误）。</summary>
        public static string Dump(Download.DownloaderOperation downloader)
        {
            var builder = new StringBuilder(512);
            if (downloader == null)
            {
                builder.AppendLine("downloader: <null>");
                return builder.ToString();
            }

            builder.Append("downloader: tasks=").Append(downloader.Tasks.Count)
                .Append(" totalBytes=").Append(downloader.TotalDownloadBytes)
                .Append(" skipped=").Append(downloader.SkippedCount)
                .Append(" completed=").Append(downloader.Statistics.CompletedCount)
                .Append(" failed=").Append(downloader.Statistics.FailedCount)
                .AppendLine();

            IReadOnlyList<Download.DownloadTask> tasks = downloader.Tasks;
            for (int i = 0; i < tasks.Count; i++)
            {
                DownloadDump dump = Describe(tasks[i]);
                builder.Append("task: ").Append(dump.BundleName)
                    .Append(" state=").Append(dump.State)
                    .Append(" bytes=").Append(dump.DownloadedBytes).Append('/').Append(dump.TotalBytes)
                    .Append(" requesters=").Append(dump.RequesterCount);

                if (!string.IsNullOrEmpty(dump.Error))
                {
                    builder.Append(" error=").Append(dump.Error);
                }

                builder.AppendLine();
            }

            IReadOnlyList<string> failed = downloader.Statistics.FailedBundles;
            if (failed.Count > 0)
            {
                builder.Append("failed bundles: ").AppendLine(string.Join(",", failed));
            }

            return builder.ToString();
        }

        private static BundleDump Describe(BundleLoader loader)
        {
            return new BundleDump
            {
                BundleName = loader.BundleName,
                FileName = loader.FileName,
                ProviderCount = loader.ProviderCount,
                EffectivePriority = loader.EffectivePriority,
                IsLoaded = loader.IsLoaded,
                IsFailed = loader.IsFailed,
                Error = loader.Error ?? string.Empty,
            };
        }

        private static DownloadDump Describe(Download.DownloadTask task)
        {
            return new DownloadDump
            {
                BundleName = task.BundleName,
                State = task.State.ToString(),
                DownloadedBytes = task.DownloadedBytes,
                TotalBytes = task.TotalBytes,
                RequesterCount = task.RequesterCount,
                Error = task.Error ?? string.Empty,
            };
        }
    }
}
