using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Manifest;
using NextAsset.Utility;

namespace NextAsset.Editor.Collector
{
    /// <summary>收集上下文：资源来源与显式映射文件加载入口。</summary>
    public sealed class CollectorContext
    {
        public ICollectorAssetSource Source { get; set; }

        public Func<string, IReadOnlyDictionary<string, string>> MappingFileLoader { get; set; }

        /// <summary>是否校验资源路径里的 Unicode 格式控制字符；默认开启。</summary>
        public bool EnableAssetPathValidation { get; set; } = true;

        /// <summary>
        /// 是否让被多个包共享的资源单独成包：与 YooAsset 的共享资源打包规则一致。
        /// 关闭时共享资源只保留在首个包里，由其它包通过依赖下标引用。
        /// </summary>
        public bool PackSharedAssetsAlone { get; set; }
    }

    /// <summary>收集主流程：按组过滤、展开闭包、分包、求寻址键并做冲突检测；任一步失败即短路。</summary>
    public static class CollectorRunner
    {
        /// <summary>
        /// 按包收集：只处理指定收集包里的组。包名与运行时包名是同一个（YooAsset 语义），
        /// 不传时使用首个收集包。
        /// </summary>
        public static CollectResult Run(CollectorConfig config, CollectorContext context, string packageName = null)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            CollectorPackage package = string.IsNullOrEmpty(packageName)
                ? config.FirstPackage
                : config.FindPackage(packageName);
            if (package == null)
            {
                return Fail(
                    new CollectResult(),
                    ECollectFailure.InvalidGroup,
                    "收集配置里没有名为 " + packageName + " 的收集包");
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

            IReadOnlyList<CollectGroup> groups = package.Groups;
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

                IGroupActiveRule activeRule = null;
                if (!string.IsNullOrEmpty(group.ActiveRuleName))
                {
                    activeRule = CollectorRuleCatalog.CreateActiveRule(group.ActiveRuleName);
                    if (activeRule == null)
                    {
                        return Fail(result, ECollectFailure.InvalidGroup,
                            "未知的组启用规则: " + group.ActiveRuleName + "（组 " + group.Name + "）");
                    }
                }

                IAssetFilterRule filterRule = null;
                if (!string.IsNullOrEmpty(group.AssetFilterRuleName))
                {
                    filterRule = CollectorRuleCatalog.CreateAssetFilterRule(group.AssetFilterRuleName);
                    if (filterRule == null)
                    {
                        return Fail(result, ECollectFailure.InvalidGroup,
                            "未知的资源过滤规则: " + group.AssetFilterRuleName + "（组 " + group.Name + "）");
                    }
                }

                // 组开关与规则是「都满足才收集」：Enabled 是人工总开关，规则用来表达条件启用。
                if (activeRule != null && !activeRule.IsActive(group, context))
                {
                    continue;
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

                        if (filterRule != null && !filterRule.Keep(group, path, context))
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

                // 自定义寻址规则优先：组里填了规则名就走它，否则用内建枚举（旧资产生为默认行为）。
                IAddressRuleProvider customAddressRule = null;
                AddressRules rules = null;
                if (!string.IsNullOrEmpty(group.AddressRuleName))
                {
                    customAddressRule = CollectorRuleCatalog.CreateAddressRule(group.AddressRuleName);
                    if (customAddressRule == null)
                    {
                        return Fail(
                            result,
                            ECollectFailure.InvalidGroup,
                            "收集组 " + group.Name + " 的寻址规则不存在: " + group.AddressRuleName
                            + "；可用: " + string.Join(", ", CollectorRuleCatalog.AddressRuleNames));
                    }
                }
                else
                {
                    rules = CollectorRule.BuildAddressRules(group, context, out string ruleError);
                    if (rules == null)
                    {
                        ECollectFailure failure = group.AddressRule == EAddressRule.ExplicitMapping
                            ? ECollectFailure.MissingMappingFile
                            : ECollectFailure.InvalidGroup;
                        return Fail(result, failure, ruleError);
                    }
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
                    string address;
                    if (customAddressRule != null)
                    {
                        // 自定义规则只决定收集根资源的键；依赖仍用完整路径，保证唯一。
                        address = null;
                        if (isRoot)
                        {
                            address = customAddressRule.GetAddress(group, path, context, out string addressError);
                            if (address == null)
                            {
                                return Fail(
                                    result,
                                    ECollectFailure.InvalidGroup,
                                    string.IsNullOrEmpty(addressError) ? "寻址规则返回空键: " + path : addressError);
                            }
                        }
                        else
                        {
                            address = AddressRules.FullPathAddress(path);
                        }
                    }
                    else
                    {
                        address = isRoot ? rules.Evaluate(path) : AddressRules.FullPathAddress(path);
                    }

                    address = address.ToLowerInvariant();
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

                // 旧配置里的 3 曾是 RawFile：枚举值已移除，但已保存的组仍带着它。
                // 静默降级会把「非 AssetBundle 文件」当成普通资源打包，必须显式拒绝并给出改法。
                if (!Enum.IsDefined(typeof(EBundlePackStrategy), group.PackStrategy))
                {
                    return Fail(
                        result,
                        ECollectFailure.InvalidGroup,
                        "收集组 " + group.Name + " 的打包策略 " + (int)group.PackStrategy + " 已不再支持（RawFile 已移除）："
                        + "改用 WholeFolder / PerAsset / MergeByTopLevelFolder；"
                        + "非 AssetBundle 文件按 .bytes 暂存后被导入为 TextAsset 正常打包。");
                }

                List<CollectedBundle> packed;
                if (!string.IsNullOrEmpty(group.BundlePackRule))
                {
                    IBundlePackRule customPackRule = CollectorRuleCatalog.CreatePackRule(group.BundlePackRule);
                    if (customPackRule == null)
                    {
                        return Fail(
                            result,
                            ECollectFailure.InvalidGroup,
                            "收集组 " + group.Name + " 的打包规则不存在: " + group.BundlePackRule
                            + "；可用: " + string.Join(", ", CollectorRuleCatalog.PackRuleNames));
                    }

                    try
                    {
                        packed = customPackRule.Pack(
                            group,
                            CollectorRule.GetCollectRoot(group.CollectPath),
                            closure.Assets,
                            group.Tags) ?? new List<CollectedBundle>();
                    }
                    catch (Exception exception)
                    {
                        // 自定义规则是用户代码：异常必须变成可读的收集失败，而不是拖垮整个构建。
                        return Fail(
                            result,
                            ECollectFailure.InvalidGroup,
                            "打包规则 " + customPackRule.Name + " 抛异常: " + exception.Message);
                    }
                }
                else
                {
                    packed = BundlePackStrategies.Pack(
                        group.PackStrategy,
                        group.Name,
                        CollectorRule.GetCollectRoot(group.CollectPath),
                        closure.Assets,
                        group.Tags);
                }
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

            if (context.EnableAssetPathValidation)
            {
                List<string> invalidPaths = AssetPathValidator.FindInvalid(assetOrder);
                if (invalidPaths.Count > 0)
                {
                    return Fail(
                        result,
                        ECollectFailure.InvalidAssetPath,
                        "资源路径含 Unicode 格式控制字符: " + string.Join(", ", invalidPaths));
                }
            }

            ConsolidateSharedAssets(result, context.PackSharedAssetsAlone);
            PropagateBundleTags(result, package);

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
        private static void ConsolidateSharedAssets(CollectResult result, bool packShareAlone)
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
                if (packShareAlone)
                {
                    // 共享资源单独成包：各包都不再持有它，改由依赖包下标引用这份独立包。
                    for (int i = 0; i < pair.Value.Count; i++)
                    {
                        pair.Value[i].AssetPaths.Remove(pair.Key);
                    }

                    var shareBundle = new CollectedBundle(
                        ShareBundleNameOf(pair.Key),
                        new[] { pair.Key },
                        Array.Empty<string>());
                    if (!CollectorRule.IsValidBundleName(shareBundle.BundleName))
                    {
                        // 名字非法时退回「保留在首个包」的保守策略，不让构建因共享资源命名失败。
                        pair.Value[0].AssetPaths.Add(pair.Key);
                    }
                    else
                    {
                        result.Bundles.Add(shareBundle);
                    }
                }
                else
                {
                    for (int i = 1; i < pair.Value.Count; i++)
                    {
                        pair.Value[i].AssetPaths.Remove(pair.Key);
                    }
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

        /// <summary>
        /// 标签沿依赖关系传染：主资源的标签先落到它所在的包，再落到它依赖的包。
        /// 让「按标签拷贝首包」能命中被依赖的共享包，与 YooAsset 的 ProcessBundleTags 语义一致。
        /// </summary>
        private static void PropagateBundleTags(CollectResult result, CollectorPackage package)
        {
            var bundleByName = new Dictionary<string, CollectedBundle>(StringComparer.Ordinal);
            for (int i = 0; i < result.Bundles.Count; i++)
            {
                bundleByName[result.Bundles[i].BundleName] = result.Bundles[i];
            }

            var tagsByBundle = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            for (int i = 0; i < package.Groups.Count; i++)
            {
                CollectGroup group = package.Groups[i];
                if (group == null || !group.Enabled || group.Tags == null || group.Tags.Length == 0)
                {
                    continue;
                }

                for (int b = 0; b < result.Bundles.Count; b++)
                {
                    CollectedBundle bundle = result.Bundles[b];
                    if (!BelongsToGroup(package, group, bundle))
                    {
                        continue;
                    }

                    AddTags(tagsByBundle, bundle.BundleName, group.Tags);
                }
            }

            // 依赖闭包里出现、但组标签没覆盖到的包，从「主资源的标签」补齐。
            for (int i = 0; i < result.Assets.Count; i++)
            {
                string path = result.Assets[i];
                if (!result.TagsByPath.TryGetValue(path, out string[] assetTags) || assetTags.Length == 0)
                {
                    continue;
                }

                string owner = FindBundleNameOf(result, path);
                if (owner != null)
                {
                    AddTags(tagsByBundle, owner, assetTags);
                }

                if (!result.DependenciesByPath.TryGetValue(path, out string[] dependencies) || dependencies == null)
                {
                    continue;
                }

                for (int d = 0; d < dependencies.Length; d++)
                {
                    string dependencyBundle = FindBundleNameOf(result, dependencies[d]);
                    if (dependencyBundle != null && !string.Equals(dependencyBundle, owner, StringComparison.Ordinal))
                    {
                        AddTags(tagsByBundle, dependencyBundle, assetTags);
                    }
                }
            }

            foreach (KeyValuePair<string, SortedSet<string>> pair in tagsByBundle)
            {
                if (!bundleByName.TryGetValue(pair.Key, out CollectedBundle bundle))
                {
                    continue;
                }

                var merged = new SortedSet<string>(bundle.Tags, StringComparer.Ordinal);
                merged.UnionWith(pair.Value);
                bundle.Tags = new List<string>(merged).ToArray();
            }
        }

        private static bool BelongsToGroup(CollectorPackage package, CollectGroup group, CollectedBundle bundle)
        {
            string root = CollectorRule.GetCollectRoot(group.CollectPath);
            for (int i = 0; i < bundle.AssetPaths.Count; i++)
            {
                string path = bundle.AssetPaths[i];
                if (string.IsNullOrEmpty(root) || path.StartsWith(root + "/", StringComparison.Ordinal) || string.Equals(path, root, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void AddTags(Dictionary<string, SortedSet<string>> tagsByBundle, string bundleName, string[] tags)
        {
            if (!tagsByBundle.TryGetValue(bundleName, out SortedSet<string> set))
            {
                set = new SortedSet<string>(StringComparer.Ordinal);
                tagsByBundle[bundleName] = set;
            }

            for (int i = 0; i < tags.Length; i++)
            {
                if (!string.IsNullOrEmpty(tags[i]))
                {
                    set.Add(tags[i]);
                }
            }
        }

        private static string FindBundleNameOf(CollectResult result, string assetPath)
        {
            for (int i = 0; i < result.Bundles.Count; i++)
            {
                if (result.Bundles[i].AssetPaths.Contains(assetPath))
                {
                    return result.Bundles[i].BundleName;
                }
            }

            return null;
        }

        /// <summary>共享资源独立包名：`share_&lt;资源文件名去扩展名&gt;`，冲突时追加序号。</summary>
        private static string ShareBundleNameOf(string assetPath)
        {
            string fileName = assetPath;
            int slash = fileName.LastIndexOf('/');
            if (slash >= 0)
            {
                fileName = fileName.Substring(slash + 1);
            }

            int dot = fileName.LastIndexOf('.');
            if (dot > 0)
            {
                fileName = fileName.Substring(0, dot);
            }

            return "share_" + fileName.Replace(' ', '_');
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