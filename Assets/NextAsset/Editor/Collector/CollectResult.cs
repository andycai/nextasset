using System;
using System.Collections.Generic;

namespace NextAsset.Editor.Collector
{
    /// <summary>收集失败原因；成功时为 None。</summary>
    public enum ECollectFailure
    {
        None = 0,
        EmptyGroup = 1,
        CyclicDependency = 2,
        AddressConflict = 3,
        MissingMappingFile = 4,
        InvalidGroup = 5,
        InvalidBundleName = 6,
        InvalidAssetPath = 7,
    }

    /// <summary>一个包划分：包名、包内资源路径集合与标签。</summary>
    public sealed class CollectedBundle
    {
        public CollectedBundle(string bundleName, IEnumerable<string> assetPaths, string[] tags)
        {
            BundleName = bundleName ?? throw new ArgumentNullException(nameof(bundleName));
            AssetPaths = new List<string>(assetPaths ?? Array.Empty<string>());
            Tags = tags ?? Array.Empty<string>();
        }

        public string BundleName { get; }

        public List<string> AssetPaths { get; }

        public string[] Tags { get; set; }
    }

    /// <summary>一个待原样交付的原生文件：寻址键、来源路径与落盘文件名。</summary>
    public sealed class CollectedRawFile
    {
        public CollectedRawFile(string address, string sourcePath, string fileName)
        {
            Address = address;
            SourcePath = sourcePath;
            FileName = fileName;
        }

        /// <summary>寻址键：运行期按它读取。</summary>
        public string Address { get; }

        /// <summary>工程内的来源路径。</summary>
        public string SourcePath { get; }

        /// <summary>交付目录里的文件名。</summary>
        public string FileName { get; }
    }

    /// <summary>收集中间结果：资源集合、包划分、寻址键、依赖关系与失败信息。</summary>
    public sealed class CollectResult
    {
        public bool Success { get; set; }

        public ECollectFailure Failure { get; set; } = ECollectFailure.None;

        public string ErrorMessage { get; set; } = string.Empty;

        public List<string> Assets { get; } = new List<string>();

        public List<string> OutOfScopeAssets { get; } = new List<string>();

        public List<string> CyclicAssets { get; } = new List<string>();

        public List<string> ConflictingAddresses { get; } = new List<string>();

        /// <summary>被多个包共同依赖、最终只保留在其中一个包内的资源（Unity 不允许同一资源进两个包）。</summary>
        public List<string> SharedAssets { get; } = new List<string>();

        public List<CollectedBundle> Bundles { get; } = new List<CollectedBundle>();

        /// <summary>原生文件：不进 AssetBundle，按地址原样交付。</summary>
        public List<CollectedRawFile> RawFiles { get; } = new List<CollectedRawFile>();

        public Dictionary<string, string> AddressByPath { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

        public Dictionary<string, string[]> DependenciesByPath { get; } = new Dictionary<string, string[]>(StringComparer.Ordinal);

        public Dictionary<string, string[]> TagsByPath { get; } = new Dictionary<string, string[]>(StringComparer.Ordinal);

        /// <summary>按包名取已有包，不存在则新建；存在时合并标签。</summary>
        public CollectedBundle GetOrAddBundle(string bundleName, string[] tags)
        {
            for (int i = 0; i < Bundles.Count; i++)
            {
                if (string.Equals(Bundles[i].BundleName, bundleName, StringComparison.Ordinal))
                {
                    if (tags != null && tags.Length > 0)
                    {
                        var merged = new List<string>(Bundles[i].Tags);
                        for (int t = 0; t < tags.Length; t++)
                        {
                            if (!merged.Contains(tags[t]))
                            {
                                merged.Add(tags[t]);
                            }
                        }

                        Bundles[i].Tags = merged.ToArray();
                    }

                    return Bundles[i];
                }
            }

            var created = new CollectedBundle(bundleName, Array.Empty<string>(), tags);
            Bundles.Add(created);
            return created;
        }
    }
}
