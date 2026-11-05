using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Collector;
using UnityEngine;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 收集配置的导入/导出与自检修复。
    /// 配置只存在 ScriptableObject 里时，跨工程复用、评审 diff、备份都只能靠 Unity 的 YAML；
    /// 这里提供一份稳定字段的文本格式（导出/导入），以及一个不改变语义的自检修复入口：
    /// 修重复包名/组名、越界枚举值、空收集路径、悬空映射文件，修完把问题列给用户。
    /// 修复只处理「确定错误」，不猜用户意图——需要业务判断的留给用户。
    /// </summary>
    public static class CollectorConfigFile
    {
        public const int FormatVersion = 1;

        /// <summary>自检发现的一条问题：位置、描述与是否已自动修复。</summary>
        public sealed class Issue
        {
            public Issue(string location, string message, bool fixedByRepair)
            {
                Location = location ?? string.Empty;
                Message = message ?? string.Empty;
                Fixed = fixedByRepair;
            }

            public string Location { get; }

            public string Message { get; }

            public bool Fixed { get; set; }
        }

        /// <summary>把配置导出成 JSON 文本（字段名即资产字段名，便于评审 diff）。</summary>
        public static string Export(CollectorConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            var document = new ConfigDocument
            {
                FormatVersion = FormatVersion,
                CriticalTag = config.CriticalTag,
                CriticalBudgetThreshold = config.CriticalBudgetThreshold,
            };

            IReadOnlyList<CollectorPackage> packages = config.Packages;
            for (int p = 0; p < packages.Count; p++)
            {
                CollectorPackage package = packages[p];
                var packageDocument = new PackageDocument
                {
                    Name = package.Name,
                    Description = package.Description,
                    Enabled = package.Enabled,
                };

                for (int g = 0; g < package.Groups.Count; g++)
                {
                    packageDocument.Groups.Add(GroupDocument.From(package.Groups[g]));
                }

                document.Packages.Add(packageDocument);
            }

            return JsonUtility.ToJson(document, true);
        }

        /// <summary>从 JSON 文本读回配置；格式不匹配或内容非法时返回 null 并给出原因。</summary>
        public static CollectorConfig Import(string json, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(json))
            {
                error = "配置文本为空";
                return null;
            }

            ConfigDocument document;
            try
            {
                document = JsonUtility.FromJson<ConfigDocument>(json);
            }
            catch (Exception exception)
            {
                error = "解析失败: " + exception.Message;
                return null;
            }

            if (document == null)
            {
                error = "解析失败: 内容不是收集配置";
                return null;
            }

            if (document.FormatVersion != FormatVersion)
            {
                error = "格式版本不支持: " + document.FormatVersion + "（期望 " + FormatVersion + "）";
                return null;
            }

            var config = ScriptableObject.CreateInstance<CollectorConfig>();
            config.CriticalTag = string.IsNullOrEmpty(document.CriticalTag)
                ? CollectorConfig.DefaultCriticalTag
                : document.CriticalTag;
            config.CriticalBudgetThreshold = document.CriticalBudgetThreshold > 0.0
                ? document.CriticalBudgetThreshold
                : CollectorConfig.DefaultCriticalBudgetThreshold;

            if (document.Packages == null || document.Packages.Count == 0)
            {
                error = "配置里没有任何收集包";
                return null;
            }

            var usedNames = new HashSet<string>(StringComparer.Ordinal);
            IReadOnlyList<CollectorPackage> seeded = config.Packages;
            bool reusableSeed = seeded.Count == 1 && seeded[0].Groups.Count == 0;

            for (int p = 0; p < document.Packages.Count; p++)
            {
                PackageDocument packageDocument = document.Packages[p];
                string packageName = string.IsNullOrEmpty(packageDocument.Name)
                    ? CollectorConfig.DefaultPackageName
                    : packageDocument.Name;

                // 旧资产的 EnsurePackages 会自动建出一个空的默认包：
                // 首个包直接改它的名字，否则会多出一个空包；重名包必须改成唯一名，不能静默丢一个。
                CollectorPackage package;
                if (p == 0 && reusableSeed)
                {
                    package = seeded[0];
                    package.Name = UniqueName(packageName, usedNames);
                }
                else
                {
                    string uniqueName = UniqueName(packageName, usedNames);
                    package = config.AddPackage(uniqueName);
                    if (package == null)
                    {
                        // 极端情形：名字已被内建默认包占用，换一个后缀重试。
                        package = config.AddPackage(UniqueName(uniqueName, usedNames));
                    }

                    if (package == null)
                    {
                        error = "无法建立收集包: " + packageName;
                        return null;
                    }
                }

                package.Description = packageDocument.Description ?? string.Empty;
                package.Enabled = packageDocument.Enabled;

                if (packageDocument.Groups == null)
                {
                    continue;
                }

                for (int g = 0; g < packageDocument.Groups.Count; g++)
                {
                    GroupDocument groupDocument = packageDocument.Groups[g];
                    if (groupDocument == null)
                    {
                        continue;
                    }

                    config.AddGroup(package, groupDocument.ToGroup());
                }
            }

            return config;
        }

        /// <summary>
        /// 自检并修复：只处理确定错误。返回发现的问题清单，Fixed 标明是否已改。
        /// 修复不写盘——调用方决定是否保存，避免窗口在用户没点保存时改资产。
        /// </summary>
        public static List<Issue> Repair(CollectorConfig config)
        {
            var issues = new List<Issue>();
            if (config == null)
            {
                issues.Add(new Issue("<config>", "配置为空", false));
                return issues;
            }

            var packageNames = new HashSet<string>(StringComparer.Ordinal);
            IReadOnlyList<CollectorPackage> packages = config.Packages;
            for (int p = 0; p < packages.Count; p++)
            {
                CollectorPackage package = packages[p];
                if (string.IsNullOrEmpty(package.Name))
                {
                    package.Name = CollectorConfig.DefaultPackageName + (p + 1);
                    issues.Add(new Issue("包 #" + p, "包名为空，已改为 " + package.Name, true));
                }

                if (!packageNames.Add(package.Name))
                {
                    string unique = MakeUniquePackageName(package.Name, packageNames);
                    packageNames.Add(unique);
                    issues.Add(new Issue("包 " + package.Name, "包名重复，已改为 " + unique, true));
                    package.Name = unique;
                }

                RepairGroups(package, issues);
            }

            if (packages.Count == 0)
            {
                issues.Add(new Issue("<config>", "配置里没有收集包", false));
            }

            return issues;
        }

        private static void RepairGroups(CollectorPackage package, List<Issue> issues)
        {
            var groupNames = new HashSet<string>(StringComparer.Ordinal);
            for (int g = package.Groups.Count - 1; g >= 0; g--)
            {
                CollectGroup group = package.Groups[g];
                if (group == null)
                {
                    package.Groups.RemoveAt(g);
                    issues.Add(new Issue("包 " + package.Name + " 组 #" + g, "空组已删除", true));
                    continue;
                }

                string location = package.Name + "/" + group.Name;
                if (string.IsNullOrWhiteSpace(group.Name))
                {
                    group.Name = "group" + (g + 1);
                    issues.Add(new Issue(location, "组名为空，已改为 " + group.Name, true));
                }

                if (!groupNames.Add(group.Name))
                {
                    string unique = group.Name + "_" + (g + 1);
                    groupNames.Add(unique);
                    issues.Add(new Issue(location, "组名重复，已改为 " + unique, true));
                    group.Name = unique;
                }

                if (string.IsNullOrWhiteSpace(group.CollectPath))
                {
                    issues.Add(new Issue(location, "收集路径为空，该组会被判为无效", false));
                }

                if (!Enum.IsDefined(typeof(EBundlePackStrategy), group.PackStrategy))
                {
                    group.PackStrategy = EBundlePackStrategy.WholeFolder;
                    issues.Add(new Issue(location, "打包策略越界，已改为 WholeFolder", true));
                }

                if (!Enum.IsDefined(typeof(EAddressRule), group.AddressRule))
                {
                    group.AddressRule = EAddressRule.PathWithoutExtension;
                    issues.Add(new Issue(location, "寻址规则越界，已改为 PathWithoutExtension", true));
                }

                if (group.AddressRule == EAddressRule.ExplicitMapping
                    && !string.IsNullOrEmpty(group.MappingFilePath)
                    && !File.Exists(BuildPaths.ResolveProjectPath(group.MappingFilePath)))
                {
                    issues.Add(new Issue(location, "映射文件不存在: " + group.MappingFilePath, false));
                }

                group.IgnorePatterns ??= Array.Empty<string>();
                group.Tags ??= Array.Empty<string>();
            }
        }

        private static string UniqueName(string name, HashSet<string> used)
        {
            string candidate = string.IsNullOrEmpty(name) ? CollectorConfig.DefaultPackageName : name;
            if (used.Add(candidate))
            {
                return candidate;
            }

            int suffix = 2;
            while (!used.Add(candidate + "_" + suffix))
            {
                suffix++;
            }

            return candidate + "_" + suffix;
        }

        private static string MakeUniquePackageName(string name, HashSet<string> used)
        {
            int suffix = 2;
            string candidate = name + "_" + suffix;
            while (used.Contains(candidate))
            {
                suffix++;
                candidate = name + "_" + suffix;
            }

            return candidate;
        }

        [Serializable]
        private sealed class ConfigDocument
        {
            public int FormatVersion;
            public string CriticalTag;
            public double CriticalBudgetThreshold;
            public List<PackageDocument> Packages = new List<PackageDocument>();
        }

        [Serializable]
        private sealed class PackageDocument
        {
            public string Name;
            public string Description;
            public bool Enabled = true;
            public List<GroupDocument> Groups = new List<GroupDocument>();
        }

        [Serializable]
        private sealed class GroupDocument
        {
            public string Name;
            public string Description;
            public bool Enabled = true;
            public string CollectPath;
            public int PackStrategy;
            public int AddressRule;
            public string AddressPrefix;
            public string MappingFilePath;

            /// <summary>自定义打包/寻址规则名；空串表示用内建枚举（与旧配置等价）。</summary>
            public string BundlePackRule;
            public string AddressRuleName;
            public string[] IgnorePatterns;
            public string[] Tags;

            public static GroupDocument From(CollectGroup group)
            {
                return new GroupDocument
                {
                    Name = group.Name,
                    Description = group.Description,
                    Enabled = group.Enabled,
                    CollectPath = group.CollectPath,
                    PackStrategy = (int)group.PackStrategy,
                    AddressRule = (int)group.AddressRule,
                    AddressPrefix = group.AddressPrefix,
                    MappingFilePath = group.MappingFilePath,
                    BundlePackRule = group.BundlePackRule ?? string.Empty,
                    AddressRuleName = group.AddressRuleName ?? string.Empty,
                    IgnorePatterns = group.IgnorePatterns,
                    Tags = group.Tags,
                };
            }

            public CollectGroup ToGroup()
            {
                return new CollectGroup
                {
                    Name = string.IsNullOrEmpty(Name) ? "group" : Name,
                    Description = Description ?? string.Empty,
                    Enabled = Enabled,
                    CollectPath = string.IsNullOrEmpty(CollectPath) ? "Assets" : CollectPath,
                    PackStrategy = (EBundlePackStrategy)PackStrategy,
                    AddressRule = (EAddressRule)AddressRule,
                    AddressPrefix = AddressPrefix ?? string.Empty,
                    MappingFilePath = MappingFilePath ?? string.Empty,
                    BundlePackRule = BundlePackRule ?? string.Empty,
                    AddressRuleName = AddressRuleName ?? string.Empty,
                    IgnorePatterns = IgnorePatterns ?? Array.Empty<string>(),
                    Tags = Tags ?? Array.Empty<string>(),
                };
            }
        }
    }
}
