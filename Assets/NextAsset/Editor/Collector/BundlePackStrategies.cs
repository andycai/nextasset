using System;
using System.Collections.Generic;
using NextAsset.Utility;

namespace NextAsset.Editor.Collector
{
    /// <summary>三种打包策略：把一组资源按策略划分为包集合。</summary>
    public static class BundlePackStrategies
    {
        /// <summary>
        /// 按策略分包；包名分别为组名、资源相对路径（/ 替换为 _）、相对收集根目录的第一级目录名，统一小写。
        /// <para>
        /// 小写不是风格选择：引擎构建时会把 AssetBundle 名转成小写写盘，而构建后的收尾（读回包体、算哈希）
        /// 与结果校验都拿计划里的包名去对磁盘，大小写不同就会在大小写敏感的文件系统上直接失败，
        /// 或者被判成「构建结果与计划不一致」。所以在计划阶段就统一成引擎实际会用的名字。
        /// </para>
        /// </summary>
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
                        // 包名必须是安全单段名：把路径分隔符替换为下划线，保留扩展名以区分同目录同基名的不同类型资源。
                        string bundleName = paths[i].Replace('/', '_').Replace('\\', '_');
                        result.Add(new CollectedBundle(bundleName, new[] { paths[i] }, tags));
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

            return LowercaseBundleNames(SplitSceneBundles(result));
        }

        /// <summary>
        /// 把包名统一成小写；返回的仍是同一个列表（就地替换，调用方持有的引用不受影响）。
        /// 见 <see cref="Pack"/> 的说明：引擎落盘的包名就是小写。
        /// </summary>
        private static List<CollectedBundle> LowercaseBundleNames(List<CollectedBundle> bundles)
        {
            for (int i = 0; i < bundles.Count; i++)
            {
                CollectedBundle bundle = bundles[i];
                string name = bundle.BundleName.ToLowerInvariant();
                if (!string.Equals(name, bundle.BundleName, StringComparison.Ordinal))
                {
                    bundles[i] = new CollectedBundle(name, bundle.AssetPaths, bundle.Tags);
                }
            }

            return bundles;
        }

        /// <summary>
        /// 场景与普通资源不能共存于同一个 AssetBundle（Unity 直接拒绝整批构建）。
        /// 把包内场景挪到独立的「&lt;包名&gt;_scenes」包，其余资源保留原名；没有混合时原样返回。
        /// </summary>
        private static List<CollectedBundle> SplitSceneBundles(List<CollectedBundle> bundles)
        {
            var result = new List<CollectedBundle>(bundles.Count);
            for (int i = 0; i < bundles.Count; i++)
            {
                CollectedBundle bundle = bundles[i];
                var scenes = new List<string>();
                var assets = new List<string>();
                for (int a = 0; a < bundle.AssetPaths.Count; a++)
                {
                    string path = bundle.AssetPaths[a];
                    if (IsScene(path))
                    {
                        scenes.Add(path);
                    }
                    else
                    {
                        assets.Add(path);
                    }
                }

                if (scenes.Count == 0 || assets.Count == 0)
                {
                    result.Add(bundle);
                    continue;
                }

                result.Add(new CollectedBundle(bundle.BundleName, assets, bundle.Tags));
                result.Add(new CollectedBundle(bundle.BundleName + "_scenes", scenes, bundle.Tags));
            }

            return result;
        }

        private static bool IsScene(string path)
        {
            return path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".scene", StringComparison.OrdinalIgnoreCase);
        }
    }
}
