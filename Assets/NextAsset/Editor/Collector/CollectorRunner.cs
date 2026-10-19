using System;
using System.Collections.Generic;
using NextAsset.Manifest;
using NextAsset.Utility;

namespace NextAsset.Editor.Collector
{
    /// <summary>收集上下文：资源来源与显式映射文件加载入口。</summary>
    public sealed class CollectorContext
    {
        public ICollectorAssetSource Source { get; set; }

        public Func<string, IReadOnlyDictionary<string, string>> MappingFileLoader { get; set; }
    }

    /// <summary>收集主流程：按组过滤、展开闭包、分包、求寻址键并做冲突检测；任一步失败即短路。</summary>
    public static class CollectorRunner
    {
        public static CollectResult Run(CollectorConfig config, CollectorContext context)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            var result = new CollectResult();
            ICollectorAssetSource source = context.Source;
            if (source == null)
            {
                return Fail(result, ECollectFailure.InvalidGroup, "收集上下文缺少资源来源");
            }

            var pathToAddress = new Dictionary<string, string>(StringComparer.Ordinal);
            var rootAddressed = new HashSet<string>(StringComparer.Ordinal);
            var dependencies = new Dictionary<string, string[]>(StringComparer.Ordinal);
            var tagsByPath = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var assetOrder = new List<string>();
            var outOfScope = new List<string>();
            var bundleContent = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            IReadOnlyList<CollectGroup> groups = config.Groups;
            for (int g = 0; g < groups.Count; g++)
            {
                CollectGroup group = groups[g];
                if (group == null || !group.Enabled)
                {
                    continue;
                }

                if (string.IsNullOrEmpty(group.Name))
                {
                    return Fail(result, ECollectFailure.InvalidGroup, "收集组缺少名称");
                }

                var kept = new List<string>();
                IReadOnlyList<string> found = source.FindAssets(group.CollectPath);
                if (found != null)
                {
                    for (int i = 0; i < found.Count; i++)
                    {
                        string path = PathUtility.Normalize(found[i]);
                        if (string.IsNullOrEmpty(path) || kept.Contains(path) || IsIgnored(path, group.IgnorePatterns))
                        {
                            continue;
                        }

                        kept.Add(path);
                    }
                }

                if (kept.Count == 0)
                {
                    return Fail(result, ECollectFailure.EmptyGroup, "收集组 " + group.Name + " 未收集到任何资源");
                }

                kept.Sort(StringComparer.Ordinal);
                DependencyClosure closure = DependencyCollector.Expand(source, kept);
                if (!closure.Success)
                {
                    result.CyclicAssets.AddRange(closure.Cycle);
                    return Fail(result, ECollectFailure.CyclicDependency, "循环依赖: " + string.Join(", ", closure.Cycle));
                }

                AddressRules rules = CollectorRule.BuildAddressRules(group, context, out string ruleError);
                if (rules == null)
                {
                    ECollectFailure failure = group.AddressRule == EAddressRule.ExplicitMapping
                        ? ECollectFailure.MissingMappingFile
                        : ECollectFailure.InvalidGroup;
                    return Fail(result, failure, ruleError);
                }

                // 只有收集根（本组直接收集到的资源）套用组寻址规则；依赖闭包内的资源改用去扩展名路径寻址，
                // 保证寻址键唯一：美术与配置依赖常出现同名不同扩展名的资源（如 .mat 与 .tif）。
                var rootSet = new HashSet<string>(kept, StringComparer.Ordinal);
                var closureAssets = new List<string>(closure.Assets);
                closureAssets.Sort(StringComparer.Ordinal);
                for (int i = 0; i < closureAssets.Count; i++)
                {
                    string path = closureAssets[i];
                    bool isRoot = rootSet.Contains(path);
                    string address = (isRoot ? rules.Evaluate(path) : AddressRules.FullPathAddress(path)).ToLowerInvariant();
                    if (pathToAddress.TryGetValue(path, out string existing))
                    {
                        bool existingIsRoot = rootAddressed.Contains(path);
                        if (existingIsRoot && isRoot && !string.Equals(existing, address, StringComparison.Ordinal))
                        {
                            return Fail(
                                result,
                                ECollectFailure.AddressConflict,
                                "资源 " + path + " 同时映射到 " + existing + " 与 " + address);
                        }

                        // 收集根可覆盖此前作为依赖写入的路径寻址；依赖不得覆盖收集根的寻址。
                        if (isRoot && !existingIsRoot)
                        {
                            pathToAddress[path] = address;
                            rootAddressed.Add(path);
                        }

                        continue;
                    }

                    pathToAddress[path] = address;
                    assetOrder.Add(path);
                    if (isRoot)
                    {
                        rootAddressed.Add(path);
                    }

                    if (!tagsByPath.TryGetValue(path, out List<string> tags))
                    {
                        tags = new List<string>();
                        tagsByPath[path] = tags;
                    }

                    if (group.Tags != null)
                    {
                        for (int t = 0; t < group.Tags.Length; t++)
                        {
                            if (!string.IsNullOrEmpty(group.Tags[t]) && !tags.Contains(group.Tags[t]))
                            {
                                tags.Add(group.Tags[t]);
                            }
                        }
                    }
                }

                var allowed = new HashSet<string>(closure.Assets, StringComparer.Ordinal);
                for (int i = 0; i < closureAssets.Count; i++)
                {
                    string path = closureAssets[i];
                    var direct = new List<string>();
                    IReadOnlyList<string> rawDependencies = source.GetDependencies(path);
                    if (rawDependencies != null)
                    {
                        for (int d = 0; d < rawDependencies.Count; d++)
                        {
                            string dependency = PathUtility.Normalize(rawDependencies[d]);
                            if (string.IsNullOrEmpty(dependency)
                                || string.Equals(dependency, path, StringComparison.Ordinal)
                                || !allowed.Contains(dependency)
                                || direct.Contains(dependency))
                            {
                                continue;
                            }

                            direct.Add(dependency);
                        }
                    }

                    direct.Sort(StringComparer.Ordinal);
                    dependencies[path] = direct.ToArray();
                }

                for (int i = 0; i < closure.OutOfScopeAssets.Count; i++)
                {
                    if (!outOfScope.Contains(closure.OutOfScopeAssets[i]))
                    {
                        outOfScope.Add(closure.OutOfScopeAssets[i]);
                    }
                }

                List<CollectedBundle> packed = BundlePackStrategies.Pack(
                    group.PackStrategy,
                    group.Name,
                    CollectorRule.GetCollectRoot(group.CollectPath),
                    closure.Assets,
                    group.Tags);
                for (int b = 0; b < packed.Count; b++)
                {
                    CollectedBundle incoming = packed[b];

                    // 收集阶段校验包名合法性：非法即失败，不做静默改写。
                    if (!CollectorRule.IsValidBundleName(incoming.BundleName))
                    {
                        return Fail(
                            result,
                            ECollectFailure.InvalidBundleName,
                            "包名非法（必须是安全单段名）: " + incoming.BundleName);
                    }

                    var incomingContent = new List<string>(incoming.AssetPaths);
                    incomingContent.Sort(StringComparer.Ordinal);
                    if (bundleContent.TryGetValue(incoming.BundleName, out List<string> existingContent))
                    {
                        // 跨包重名：同名包内容必须一致，内容不同即失败。
                        if (!ListEquals(existingContent, incomingContent))
                        {
                            return Fail(
                                result,
                                ECollectFailure.InvalidBundleName,
                                "包名重名且内容不同: " + incoming.BundleName);
                        }
                    }
                    else
                    {
                        bundleContent[incoming.BundleName] = incomingContent;
                    }

                    CollectedBundle target = result.GetOrAddBundle(incoming.BundleName, incoming.Tags);
                    for (int a = 0; a < incoming.AssetPaths.Count; a++)
                    {
                        if (!target.AssetPaths.Contains(incoming.AssetPaths[a]))
                        {
                            target.AssetPaths.Add(incoming.AssetPaths[a]);
                        }
                    }
                }
            }

            ConsolidateSharedAssets(result);

            List<AddressConflict> conflicts = AddressConflictChecker.FindConflicts(pathToAddress);
            if (conflicts.Count > 0)
            {
                for (int i = 0; i < conflicts.Count; i++)
                {
                    result.ConflictingAddresses.Add(conflicts[i].Address);
                }

                return Fail(result, ECollectFailure.AddressConflict, "寻址冲突: " + string.Join(", ", result.ConflictingAddresses));
            }

            assetOrder.Sort(StringComparer.Ordinal);
            result.Assets.AddRange(assetOrder);
            outOfScope.Sort(StringComparer.Ordinal);
            result.OutOfScopeAssets.AddRange(outOfScope);
            foreach (KeyValuePair<string, string> pair in pathToAddress)
            {
                result.AddressByPath[pair.Key] = pair.Value;
            }

            foreach (KeyValuePair<string, string[]> pair in dependencies)
            {
                result.DependenciesByPath[pair.Key] = pair.Value;
            }

            foreach (KeyValuePair<string, List<string>> pair in tagsByPath)
            {
                result.TagsByPath[pair.Key] = pair.Value.ToArray();
            }

            result.Success = true;
            return result;
        }

        /// <summary>
        /// 同一资源只允许出现在一个包里：两个收集组的依赖闭包重叠时，共享资源会被同时写进两个包，
        /// Unity 会以「assigned to more than one AssetBundle」拒绝整批构建。
        /// 这里按包名序保留第一个包、从其余包移除；被依赖方通过清单里的依赖包下标继续解析到它。
        /// </summary>
        private static void ConsolidateSharedAssets(CollectResult result)
        {
            var owners = new Dictionary<string, List<CollectedBundle>>(StringComparer.Ordinal);
            for (int i = 0; i < result.Bundles.Count; i++)
            {
                CollectedBundle bundle = result.Bundles[i];
                for (int a = 0; a < bundle.AssetPaths.Count; a++)
                {
                    string path = bundle.AssetPaths[a];
                    if (!owners.TryGetValue(path, out List<CollectedBundle> list))
                    {
                        list = new List<CollectedBundle>();
                        owners[path] = list;
                    }

                    list.Add(bundle);
                }
            }

            var shared = new List<string>();
            foreach (KeyValuePair<string, List<CollectedBundle>> pair in owners)
            {
                if (pair.Value.Count < 2)
                {
                    continue;
                }

                pair.Value.Sort((left, right) => string.CompareOrdinal(left.BundleName, right.BundleName));
                for (int i = 1; i < pair.Value.Count; i++)
                {
                    pair.Value[i].AssetPaths.Remove(pair.Key);
                }

                shared.Add(pair.Key);
            }

            shared.Sort(StringComparer.Ordinal);
            result.SharedAssets.AddRange(shared);

            // 被清空的包不再写出：空包既没有资源也没有意义，留着会让构建产出零长度包体。
            for (int i = result.Bundles.Count - 1; i >= 0; i--)
            {
                if (result.Bundles[i].AssetPaths.Count == 0)
                {
                    result.Bundles.RemoveAt(i);
                }
            }
        }

        private static bool ListEquals(List<string> left, List<string> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            for (int i = 0; i < left.Count; i++)
            {
                if (!string.Equals(left[i], right[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsIgnored(string path, string[] patterns)
        {
            if (patterns == null)
            {
                return false;
            }

            for (int i = 0; i < patterns.Length; i++)
            {
                if (CollectorRule.MatchesPattern(path, patterns[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static CollectResult Fail(CollectResult result, ECollectFailure failure, string message)
        {
            result.Success = false;
            result.Failure = failure;
            result.ErrorMessage = message ?? string.Empty;
            return result;
        }
    }
}
