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
        private bool m_FileNameAddressing;

        /// <summary>启用按文件名寻址：取资源路径的最后一段并去除扩展名，早于去扩展名相对路径生效。</summary>
        public void SetFileNameAddressing()
        {
            m_FileNameAddressing = true;
        }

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

        /// <summary>
        /// 完整工程路径寻址（保留扩展名）；收集闭包内没有独立寻址规则的资源使用该口径。
        /// 保留扩展名是必需的：同目录同名不同扩展名的资源（.mat 与 .tif）去扩展名后会得到同一个键。
        /// </summary>
        public static string FullPathAddress(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                throw new ArgumentException("资源路径不得为空", nameof(assetPath));
            }

            return PathUtility.Normalize(assetPath).ToLowerInvariant();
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

            if (m_FileNameAddressing)
            {
                string source = rewritten ?? normalized;
                int lastSlash = source.LastIndexOf('/');
                return RemoveExtension(lastSlash >= 0 ? source.Substring(lastSlash + 1) : source).ToLowerInvariant();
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
