using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NextAsset.Manifest;
using NextAsset.Utility;

namespace NextAsset.Editor.Collector
{
    /// <summary>打包策略：整目录一包、每资源一包、按目录层级合并。</summary>
    public enum EBundlePackStrategy
    {
        WholeFolder = 0,
        PerAsset = 1,
        MergeByTopLevelFolder = 2,

        /// <summary>不进 AssetBundle：文件原样交付，按地址登记进清单的原生文件表。</summary>
        RawFile = 3,
    }

    /// <summary>寻址规则：去扩展名相对路径、前缀重写、显式映射、按文件名。</summary>
    public enum EAddressRule
    {
        PathWithoutExtension = 0,
        PrefixRewrite = 1,
        ExplicitMapping = 2,
        AddressByFileName = 3,
    }

    /// <summary>规则求值入口：通配匹配、收集根目录推导与寻址规则构造。</summary>
    public static class CollectorRule
    {
        /// <summary>从目录或通配模式推导收集根目录；无通配时为其自身，通配时取首个通配符前的目录前缀。</summary>
        public static string GetCollectRoot(string folderOrPattern)
        {
            if (string.IsNullOrEmpty(folderOrPattern))
            {
                return string.Empty;
            }

            string normalized = PathUtility.Normalize(folderOrPattern);
            int wildcard = normalized.IndexOfAny(new[] { '*', '?' });
            if (wildcard >= 0)
            {
                normalized = normalized.Substring(0, wildcard);
            }

            return normalized.TrimEnd('/');
        }

        /// <summary>取资源相对收集根目录的第一级目录名；没有中间目录时退化为相对路径本身。</summary>
        public static string GetTopLevelFolder(string assetPath, string collectRoot)
        {
            string relative = PathUtility.Normalize(assetPath);
            if (!string.IsNullOrEmpty(collectRoot)
                && relative.StartsWith(collectRoot + "/", StringComparison.Ordinal))
            {
                relative = relative.Substring(collectRoot.Length + 1);
            }

            int slash = relative.IndexOf('/');
            return slash > 0 ? relative.Substring(0, slash) : relative;
        }

        /// <summary>包名规范校验：必须是非空单段名，不含 / 与 \，且不含双点。</summary>
        public static bool IsValidBundleName(string bundleName)
        {
            if (string.IsNullOrEmpty(bundleName))
            {
                return false;
            }

            if (bundleName.IndexOf('/') >= 0 || bundleName.IndexOf('\\') >= 0)
            {
                return false;
            }

            return bundleName.IndexOf("..", StringComparison.Ordinal) < 0;
        }

        /// <summary>通配匹配：模式不含斜杠时对文件名匹配，含斜杠时对完整路径匹配；支持 *、** 与 ?。</summary>
        public static bool MatchesPattern(string path, string pattern)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(pattern))
            {
                return false;
            }

            string normalized = PathUtility.Normalize(path);
            string target = pattern.IndexOf('/') < 0 ? GetFileName(normalized) : normalized;
            return Regex.IsMatch(target, "^" + GlobToRegex(pattern) + "$", RegexOptions.CultureInvariant);
        }

        /// <summary>按组配置构造寻址规则；显式映射文件缺失时返回 null 并置错误描述。</summary>
        public static AddressRules BuildAddressRules(CollectGroup group, CollectorContext context, out string error)
        {
            error = null;
            if (group == null)
            {
                error = "收集组为空";
                return null;
            }

            var rules = new AddressRules();
            switch (group.AddressRule)
            {
                case EAddressRule.PathWithoutExtension:
                    return rules;

                case EAddressRule.PrefixRewrite:
                    string root = GetCollectRoot(group.CollectPath);
                    if (!string.IsNullOrEmpty(root))
                    {
                        rules.AddFolderRule(root, group.AddressPrefix ?? string.Empty);
                    }

                    return rules;

                case EAddressRule.AddressByFileName:
                    rules.SetFileNameAddressing();
                    return rules;

                case EAddressRule.ExplicitMapping:
                    if (string.IsNullOrEmpty(group.MappingFilePath))
                    {
                        error = "收集组 " + group.Name + " 未配置映射文件路径";
                        return null;
                    }

                    IReadOnlyDictionary<string, string> mapping = context?.MappingFileLoader?.Invoke(group.MappingFilePath);
                    if (mapping == null)
                    {
                        error = "映射文件缺失: " + group.MappingFilePath;
                        return null;
                    }

                    foreach (KeyValuePair<string, string> pair in mapping)
                    {
                        rules.AddExplicitMapping(pair.Key, pair.Value);
                    }

                    return rules;

                default:
                    error = "未知寻址规则: " + group.AddressRule;
                    return null;
            }
        }

        private static string GetFileName(string normalizedPath)
        {
            int slash = normalizedPath.LastIndexOf('/');
            return slash >= 0 ? normalizedPath.Substring(slash + 1) : normalizedPath;
        }

        private static string GlobToRegex(string pattern)
        {
            var builder = new System.Text.StringBuilder(pattern.Length * 2);
            for (int i = 0; i < pattern.Length; i++)
            {
                char c = pattern[i];
                if (c == '*')
                {
                    if (i + 1 < pattern.Length && pattern[i + 1] == '*')
                    {
                        builder.Append(".*");
                        i++;
                    }
                    else
                    {
                        builder.Append("[^/]*");
                    }

                    continue;
                }

                if (c == '?')
                {
                    builder.Append("[^/]");
                    continue;
                }

                builder.Append(Regex.Escape(c.ToString()));
            }

            return builder.ToString();
        }
    }
}
