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

    /// <summary>确定性包体写出桩：一次调用写出整批包，文件名与哈希由包名与资源集合决定。</summary>
    internal sealed class StubBundleWriter : IBundlePayloadWriter
    {
        public bool ThrowOnWrite { get; set; }

        public int WriteCount { get; private set; }

        /// <summary>写入口被调用次数；批式契约要求一次构建只调用一次。</summary>
        public int CallCount { get; private set; }

        /// <summary>非空时作为引擎自报的包集合回传，用于覆盖「引擎多产出计划外包」的校验路径。</summary>
        public IReadOnlyList<string> EngineBundleNamesOverride { get; set; }

        public BundleWriteResult WriteAll(IReadOnlyList<CollectedBundle> bundles, string outputDirectory)
        {
            CallCount++;
            if (ThrowOnWrite)
            {
                throw new InvalidOperationException("模拟包体写出失败");
            }

            System.IO.Directory.CreateDirectory(outputDirectory);
            var artifacts = new List<BundleArtifact>(bundles.Count);
            for (int i = 0; i < bundles.Count; i++)
            {
                CollectedBundle bundle = bundles[i];
                WriteCount++;
                // 与真实写出路径一致：产物文件名等于包名，哈希为 CRC32 小写八位十六进制。
                string filePath = System.IO.Path.Combine(outputDirectory, bundle.BundleName);
                byte[] bytes = System.Text.Encoding.UTF8.GetBytes(
                    bundle.BundleName + "|" + string.Join(",", bundle.AssetPaths));
                System.IO.File.WriteAllBytes(filePath, bytes);
                artifacts.Add(new BundleArtifact(
                    bundle.BundleName, filePath, CRC32.Compute(bytes).ToString("x8"), bytes.LongLength));
            }

            return new BundleWriteResult(artifacts, EngineBundleNamesOverride);
        }
    }
}
