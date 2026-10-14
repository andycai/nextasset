using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NextAsset.Editor.Collector;
using NextAsset.Utility;

namespace NextAsset.Editor.Build
{
    /// <summary>关键资源体积报告：最高优先级档资源的总体积、占比与告警标记。</summary>
    public sealed class CriticalBudgetReport
    {
        public CriticalBudgetReport(
            string criticalTag,
            double threshold,
            long criticalBytes,
            long totalBytes,
            bool exceeded)
        {
            CriticalTag = criticalTag ?? string.Empty;
            Threshold = threshold;
            CriticalBytes = criticalBytes;
            TotalBytes = totalBytes;
            Exceeded = exceeded;
        }

        public string CriticalTag { get; }

        public double Threshold { get; }

        public long CriticalBytes { get; }

        public long TotalBytes { get; }

        public bool Exceeded { get; }

        public double Ratio => TotalBytes <= 0 ? 0.0 : (double)CriticalBytes / TotalBytes;

        public string ToText()
        {
            var builder = new StringBuilder();
            builder.AppendLine("# NextAsset Critical Budget Report");
            builder.Append("criticalTag: ").AppendLine(CriticalTag);
            builder.Append("threshold: ").AppendLine(Threshold.ToString("0.####"));
            builder.Append("criticalBytes: ").AppendLine(CriticalBytes.ToString());
            builder.Append("totalBytes: ").AppendLine(TotalBytes.ToString());
            builder.Append("ratio: ").AppendLine(Ratio.ToString("0.####"));
            builder.Append("exceeded: ").AppendLine(Exceeded ? "true" : "false");
            return builder.ToString();
        }

        public void Write(string filePath)
        {
            string directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(filePath, ToText());
        }
    }

    /// <summary>关键资源体积统计：按收集组标签筛出关键档资源，占比超阈值时输出告警并标记报告。</summary>
    public static class CriticalBudgetReporter
    {
        public static CriticalBudgetReport Analyze(
            CollectResult collect,
            CollectorConfig config,
            ICollectorAssetSource source,
            NextLogger logger = null)
        {
            if (collect == null)
            {
                throw new ArgumentNullException(nameof(collect));
            }

            string criticalTag = config != null ? config.CriticalTag : CollectorConfig.DefaultCriticalTag;
            double threshold = config != null ? config.CriticalBudgetThreshold : CollectorConfig.DefaultCriticalBudgetThreshold;

            long criticalBytes = 0L;
            long totalBytes = 0L;
            for (int i = 0; i < collect.Assets.Count; i++)
            {
                string path = collect.Assets[i];
                long size = source != null ? source.GetFileSize(path) : 0L;
                totalBytes += size;
                if (collect.TagsByPath.TryGetValue(path, out string[] tags) && ContainsTag(tags, criticalTag))
                {
                    criticalBytes += size;
                }
            }

            double ratio = totalBytes <= 0 ? 0.0 : (double)criticalBytes / totalBytes;
            bool exceeded = totalBytes > 0 && ratio > threshold;
            if (exceeded && logger != null)
            {
                logger.Warning(
                    "关键资源体积占比 " + ratio.ToString("0.####")
                    + " 超过阈值 " + threshold.ToString("0.####")
                    + "（" + criticalBytes + "/" + totalBytes + "）");
            }

            return new CriticalBudgetReport(criticalTag, threshold, criticalBytes, totalBytes, exceeded);
        }

        private static bool ContainsTag(string[] tags, string tag)
        {
            if (tags == null || string.IsNullOrEmpty(tag))
            {
                return false;
            }

            for (int i = 0; i < tags.Length; i++)
            {
                if (string.Equals(tags[i], tag, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
