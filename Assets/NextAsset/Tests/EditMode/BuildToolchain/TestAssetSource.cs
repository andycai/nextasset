using System;
using System.Collections.Generic;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NextAsset.Utility;

namespace NextAsset.BuildToolchain.Tests
{
    /// <summary>内存资源来源：测试用确定性枚举、依赖、大小与时间戳。</summary>
    internal sealed class TestAssetSource : ICollectorAssetSource
    {
        private readonly List<string> m_All = new List<string>();
        private readonly Dictionary<string, List<string>> m_Dependencies = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, long> m_Sizes = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly Dictionary<string, long> m_Times = new Dictionary<string, long>(StringComparer.Ordinal);

        public TestAssetSource Add(string path, long size = 1L, params string[] dependencies)
        {
            string normalized = PathUtility.Normalize(path);
            if (!m_All.Contains(normalized))
            {
                m_All.Add(normalized);
            }

            m_Sizes[normalized] = size;
            m_Times[normalized] = 1L;
            var list = new List<string>();
            if (dependencies != null)
            {
                for (int i = 0; i < dependencies.Length; i++)
                {
                    list.Add(PathUtility.Normalize(dependencies[i]));
                }
            }

            m_Dependencies[normalized] = list;
            return this;
        }

        public TestAssetSource SetTime(string path, long ticks)
        {
            m_Times[PathUtility.Normalize(path)] = ticks;
            return this;
        }

        public IReadOnlyList<string> FindAssets(string folderOrPattern)
        {
            var result = new List<string>();
            string root = CollectorRule.GetCollectRoot(folderOrPattern);
            for (int i = 0; i < m_All.Count; i++)
            {
                string path = m_All[i];
                bool byRoot = !string.IsNullOrEmpty(root)
                    && (string.Equals(path, root, StringComparison.Ordinal) || path.StartsWith(root + "/", StringComparison.Ordinal));
                bool byPattern = CollectorRule.MatchesPattern(path, folderOrPattern);
                if (byRoot || byPattern)
                {
                    result.Add(path);
                }
            }

            result.Sort(StringComparer.Ordinal);
            return result;
        }

        public IReadOnlyList<string> GetDependencies(string assetPath)
        {
            return m_Dependencies.TryGetValue(PathUtility.Normalize(assetPath), out List<string> dependencies)
                ? (IReadOnlyList<string>)dependencies
                : Array.Empty<string>();
        }

        public bool Exists(string assetPath)
        {
            return m_Sizes.ContainsKey(PathUtility.Normalize(assetPath));
        }

        public long GetFileSize(string assetPath)
        {
            return m_Sizes.TryGetValue(PathUtility.Normalize(assetPath), out long size) ? size : 0L;
        }

        public long GetLastWriteTimeUtcTicks(string assetPath)
        {
            return m_Times.TryGetValue(PathUtility.Normalize(assetPath), out long ticks) ? ticks : 0L;
        }
    }

    /// <summary>确定性包体写出桩：文件名与哈希由包名与资源集合决定。</summary>
    internal sealed class StubBundleWriter : IBundlePayloadWriter
    {
        public bool ThrowOnWrite { get; set; }

        public int WriteCount { get; private set; }

        public BundleArtifact Write(string bundleName, IReadOnlyList<string> assetPaths, string outputDirectory)
        {
            WriteCount++;
            if (ThrowOnWrite)
            {
                throw new InvalidOperationException("模拟包体写出失败");
            }

            System.IO.Directory.CreateDirectory(outputDirectory);
            string fileName = ManifestWriter.SanitizeFileName(bundleName) + ".bundle";
            string filePath = System.IO.Path.Combine(outputDirectory, fileName);
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(bundleName + "|" + string.Join(",", assetPaths));
            System.IO.File.WriteAllBytes(filePath, bytes);
            string hash = CRC32.Compute(bytes).ToString("X8");
            return new BundleArtifact(bundleName, filePath, hash, bytes.LongLength);
        }
    }
}
