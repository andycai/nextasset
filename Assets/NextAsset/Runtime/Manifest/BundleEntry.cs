using System;

namespace NextAsset.Manifest
{
    /// <summary>包条目：包名（同时作为包标识的默认值）、文件哈希、文件大小、包内主资源寻址键与标签。</summary>
    public sealed class BundleEntry
    {
        public BundleEntry(string bundleName, string fileHash, long fileSize, string[] assetAddresses, string[] tags)
        {
            BundleName = bundleName ?? throw new ArgumentNullException(nameof(bundleName));
            FileHash = fileHash ?? string.Empty;
            FileSize = fileSize;
            AssetAddresses = assetAddresses ?? Array.Empty<string>();
            Tags = tags ?? Array.Empty<string>();
        }

        public string BundleName { get; }

        public string FileHash { get; }

        public long FileSize { get; }

        public string[] AssetAddresses { get; }

        public string[] Tags { get; }
    }
}
