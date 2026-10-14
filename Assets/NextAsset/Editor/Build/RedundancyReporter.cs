using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NextAsset.Editor.Collector;

namespace NextAsset.Editor.Build
{
    /// <summary>一条冗余记录：被两个及以上包共同依赖的资源。</summary>
    public sealed class RedundancyEntry
    {
        public RedundancyEntry(string assetPath, IReadOnlyList<string> bundleNames)
        {
            AssetPath = assetPath ?? throw new ArgumentNullException(nameof(assetPath));
            BundleNames = bundleNames ?? Array.Empty<string>();
        }

        public string AssetPath { get; }

        public IReadOnlyList<string> BundleNames { get; }

        public int DependentBundleCount => BundleNames.Count;
    }

    /// <summary>冗余依赖报告：可写文件；无共享资源时条目为空但仍可写出。</summary>
    public sealed class RedundancyReport
    {
        public RedundancyReport(IReadOnlyList<RedundancyEntry> entries)
        {
            Entries = entries ?? Array.Empty<RedundancyEntry>();
        }

        public IReadOnlyList<RedundancyEntry> Entries { get; }

        public bool IsEmpty => Entries.Count == 0;

        public string ToText()
        {
            var builder = new StringBuilder();
            builder.AppendLine("# NextAsset Redundancy Report");
            builder.AppendLine("# asset\tdependentBundleCount\tbundles");
            for (int i = 0; i < Entries.Count; i++)
            {
                RedundancyEntry entry = Entries[i];
                builder.Append(entry.AssetPath);
                builder.Append('\t');
                builder.Append(entry.DependentBundleCount);
                builder.Append('\t');
                builder.Append(string.Join(",", entry.BundleNames));
                builder.Append('\n');
            }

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

    /// <summary>冗余依赖统计：按资源汇总依赖它的包名集合，筛出所属包数大于等于二的资源。</summary>
    public static class RedundancyReporter
    {
        public static RedundancyReport Generate(CollectResult collect)
        {
            var entries = new List<RedundancyEntry>();
            if (collect == null || !collect.Success)
            {
                return new RedundancyReport(entries);
            }

            var dependentBundles = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            for (int b = 0; b < collect.Bundles.Count; b++)
            {
                CollectedBundle bundle = collect.Bundles[b];
                for (int a = 0; a < bundle.AssetPaths.Count; a++)
                {
                    if (!collect.DependenciesByPath.TryGetValue(bundle.AssetPaths[a], out string[] dependencies)
                        || dependencies == null)
                    {
                        continue;
                    }

                    for (int d = 0; d < dependencies.Length; d++)
                    {
                        if (!dependentBundles.TryGetValue(dependencies[d], out SortedSet<string> owners))
                        {
                            owners = new SortedSet<string>(StringComparer.Ordinal);
                            dependentBundles[dependencies[d]] = owners;
                        }

                        owners.Add(bundle.BundleName);
                    }
                }
            }

            foreach (KeyValuePair<string, SortedSet<string>> pair in dependentBundles)
            {
                if (pair.Value.Count < 2)
                {
                    continue;
                }

                entries.Add(new RedundancyEntry(pair.Key, new List<string>(pair.Value)));
            }

            return new RedundancyReport(entries);
        }
    }
}
