using System;
using System.Collections.Generic;
using NextAsset.Utility;

namespace NextAsset.Editor.Collector
{
    /// <summary>三种打包策略：把一组资源按策略划分为包集合。</summary>
    public static class BundlePackStrategies
    {
        /// <summary>按策略分包；包名分别为组名、资源相对路径、相对收集根目录的第一级目录名。</summary>
        public static List<CollectedBundle> Pack(
            EBundlePackStrategy strategy,
            string groupName,
            string collectRoot,
            IReadOnlyList<string> assetPaths,
            string[] tags)
        {
            var result = new List<CollectedBundle>();
            var paths = new List<string>();
            if (assetPaths != null)
            {
                for (int i = 0; i < assetPaths.Count; i++)
                {
                    if (!string.IsNullOrEmpty(assetPaths[i]))
                    {
                        paths.Add(PathUtility.Normalize(assetPaths[i]));
                    }
                }
            }

            paths.Sort(StringComparer.Ordinal);
            if (paths.Count == 0)
            {
                return result;
            }

            switch (strategy)
            {
                case EBundlePackStrategy.WholeFolder:
                    result.Add(new CollectedBundle(groupName, paths, tags));
                    break;

                case EBundlePackStrategy.PerAsset:
                    for (int i = 0; i < paths.Count; i++)
                    {
                        result.Add(new CollectedBundle(paths[i], new[] { paths[i] }, tags));
                    }

                    break;

                case EBundlePackStrategy.MergeByTopLevelFolder:
                    var grouped = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
                    for (int i = 0; i < paths.Count; i++)
                    {
                        string folder = CollectorRule.GetTopLevelFolder(paths[i], collectRoot);
                        if (!grouped.TryGetValue(folder, out List<string> list))
                        {
                            list = new List<string>();
                            grouped[folder] = list;
                        }

                        list.Add(paths[i]);
                    }

                    foreach (KeyValuePair<string, List<string>> pair in grouped)
                    {
                        result.Add(new CollectedBundle(pair.Key, pair.Value, tags));
                    }

                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(strategy), "未知打包策略: " + strategy);
            }

            return result;
        }
    }
}
