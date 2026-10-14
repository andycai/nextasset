using System;
using System.Collections.Generic;
using NextAsset.Utility;

namespace NextAsset.Manifest
{
    /// <summary>寻址规则：显式映射优先，其次文件夹前缀重写，最后去扩展名相对路径；求值结果统一小写。</summary>
    public sealed class AddressRules
    {
        private readonly Dictionary<string, string> m_ExplicitMappings = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly List<FolderPrefixRule> m_FolderRules = new List<FolderPrefixRule>();

        /// <summary>注册显式映射；同一路径重复注册以后者为准。</summary>
        public void AddExplicitMapping(string assetPath, string address)
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                throw new ArgumentException("资源路径不得为空", nameof(assetPath));
            }

            if (string.IsNullOrEmpty(address))
            {
                throw new ArgumentException("寻址键不得为空", nameof(address));
            }

            m_ExplicitMappings[PathUtility.Normalize(assetPath)] = address;
        }

        /// <summary>注册文件夹前缀重写规则；同批规则中更长的源前缀优先。</summary>
        public void AddFolderRule(string sourceFolder, string targetPrefix)
        {
            if (string.IsNullOrEmpty(sourceFolder))
            {
                throw new ArgumentException("源文件夹不得为空", nameof(sourceFolder));
            }

            string source = PathUtility.Normalize(sourceFolder).TrimEnd('/');
            string target = string.IsNullOrEmpty(targetPrefix) ? string.Empty : PathUtility.Normalize(targetPrefix).TrimEnd('/');
            m_FolderRules.Add(new FolderPrefixRule(source, target));
        }

        /// <summary>求值顺序为显式映射、文件夹前缀重写、去扩展名相对路径，结果统一小写。</summary>
        public string Evaluate(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                throw new ArgumentException("资源路径不得为空", nameof(assetPath));
            }

            string normalized = PathUtility.Normalize(assetPath);
            if (m_ExplicitMappings.TryGetValue(normalized, out string explicitAddress))
            {
                return explicitAddress.ToLowerInvariant();
            }

            string rewritten = null;
            int bestPrefixLength = -1;
            for (int i = 0; i < m_FolderRules.Count; i++)
            {
                FolderPrefixRule rule = m_FolderRules[i];
                if (TryRewrite(normalized, rule.SourceFolder, rule.TargetPrefix, out string candidate)
                    && rule.SourceFolder.Length > bestPrefixLength)
                {
                    bestPrefixLength = rule.SourceFolder.Length;
                    rewritten = candidate;
                }
            }

            return rewritten != null
                ? RemoveExtension(rewritten).ToLowerInvariant()
                : RemoveExtension(normalized).ToLowerInvariant();
        }

        private static bool TryRewrite(string normalizedPath, string sourceFolder, string targetPrefix, out string rewritten)
        {
            rewritten = null;
            if (sourceFolder.Length == 0)
            {
                return false;
            }

            if (string.Equals(normalizedPath, sourceFolder, StringComparison.Ordinal))
            {
                rewritten = targetPrefix;
                return true;
            }

            if (!normalizedPath.StartsWith(sourceFolder + "/", StringComparison.Ordinal))
            {
                return false;
            }

            string tail = normalizedPath.Substring(sourceFolder.Length + 1);
            rewritten = targetPrefix.Length == 0 ? tail : targetPrefix + "/" + tail;
            return true;
        }

        private static string RemoveExtension(string path)
        {
            int slash = path.LastIndexOf('/');
            int dot = path.LastIndexOf('.');
            return dot > slash ? path.Substring(0, dot) : path;
        }

        private sealed class FolderPrefixRule
        {
            public FolderPrefixRule(string sourceFolder, string targetPrefix)
            {
                SourceFolder = sourceFolder;
                TargetPrefix = targetPrefix;
            }

            public string SourceFolder { get; }

            public string TargetPrefix { get; }
        }
    }
}
