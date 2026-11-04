using System;
using System.Collections.ObjectModel;

namespace NextAsset.Manifest
{
    /// <summary>
    /// 包条目：包名（同时作为包标识的默认值）、文件哈希、CRC32 校验码、文件大小、包内主资源寻址键与标签。
    /// 文件哈希是内容标识（也是远端的逻辑名字），CRC32 供下载校验；磁盘上的物理文件名由命名样式派生。
    /// </summary>
    public sealed class BundleEntry
    {
        public BundleEntry(string bundleName, string fileHash, long fileSize, string[] assetAddresses, string[] tags)
            : this(bundleName, fileHash, 0u, fileSize, assetAddresses, tags)
        {
        }

        public BundleEntry(
            string bundleName,
            string fileHash,
            uint fileCrc,
            long fileSize,
            string[] assetAddresses,
            string[] tags)
        {
            BundleName = bundleName ?? throw new ArgumentNullException(nameof(bundleName));
            FileHash = fileHash ?? string.Empty;
            FileCrc = fileCrc;
            FileSize = fileSize;
            m_AssetAddresses = Array.AsReadOnly((string[])(assetAddresses ?? Array.Empty<string>()).Clone());
            m_Tags = Array.AsReadOnly((string[])(tags ?? Array.Empty<string>()).Clone());
        }

        public string BundleName { get; }

        public string FileHash { get; }

        /// <summary>文件 CRC32；旧清单没有该字段时为 0，表示下载侧退回按 FileHash 校验。</summary>
        public uint FileCrc { get; }

        public long FileSize { get; }

        private readonly ReadOnlyCollection<string> m_AssetAddresses;
        public ReadOnlyCollection<string> AssetAddresses => m_AssetAddresses;

        private readonly ReadOnlyCollection<string> m_Tags;
        public ReadOnlyCollection<string> Tags => m_Tags;

        /// <summary>按清单记录的命名样式求磁盘上的物理文件名。</summary>
        public string GetFileName(EFileNameStyle style)
        {
            return BundleFileNaming.GetFileName(style, BundleName, FileHash);
        }
    }
}
