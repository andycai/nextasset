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

/// <summary>
    /// 原生文件条目：不以 AssetBundle 形式交付的原始文件（热更 dll、配置表、视频等）。
    /// <para>
    /// 它与包体的区别只在交付形态：包体要经引擎装载成 <c>AssetBundle</c>，原生文件按字节直接可用。
    /// 因此它记录地址、落盘文件名、大小与 CRC32，下载与读取共用同一份事实，不需要额外的清单。
    /// </para>
    /// </summary>
    public sealed class RawFileEntry
    {
        public RawFileEntry(string address, string fileName, long fileSize, uint fileCrc)
        {
            Address = address ?? throw new ArgumentNullException(nameof(address));
            FileName = string.IsNullOrEmpty(fileName) ? address : fileName;
            FileSize = fileSize;
            FileCrc = fileCrc;
        }

        /// <summary>寻址键：运行期按它读取，通常是不含扩展名的产物名。</summary>
        public string Address { get; }

        /// <summary>落盘文件名：远端地址与本地文件名都用它，等于包名派生后的物理名。</summary>
        public string FileName { get; }

        /// <summary>文件字节数；未知时为 0（下载侧按未知处理）。</summary>
        public long FileSize { get; }

        /// <summary>文件 CRC32；为 0 表示清单没有记录，下载侧退回不做内容校验。</summary>
        public uint FileCrc { get; }
    }
}
