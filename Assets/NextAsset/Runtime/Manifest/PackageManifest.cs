using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;

namespace NextAsset.Manifest
{
    /// <summary>清单容器：格式版本、包名、包版本、包体命名样式、资源数组、包数组与原生文件数组，并建立运行时索引。</summary>
    public sealed class PackageManifest
    {
        /// <summary>当前实现写出的格式版本；读取到更高版本一律失败。</summary>
        public const int CurrentFormatVersion = 4;

        /// <summary>
        /// 仍可读取的最小格式版本：v1 没有命名样式与 CRC32 字段，按 BundleName 与 0 补齐；
        /// v1/v2 的资源条目没有独立的包内加载键，按展示名补齐（它们的历史产物必须重新构建）。
        /// </summary>
        public const int MinSupportedFormatVersion = 1;

        private readonly Dictionary<string, AssetEntry> m_AssetsByAddress = new Dictionary<string, AssetEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, BundleEntry> m_BundlesByName = new Dictionary<string, BundleEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, BundleEntry> m_BundlesByIdentifier = new Dictionary<string, BundleEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, RawFileEntry> m_RawFilesByAddress = new Dictionary<string, RawFileEntry>(StringComparer.Ordinal);

        public PackageManifest(
            int formatVersion,
            string packageName,
            string packageVersion,
            AssetEntry[] assets,
            BundleEntry[] bundles,
            EFileNameStyle outputNameStyle = EFileNameStyle.BundleName,
            RawFileEntry[] rawFiles = null)
        {
            FormatVersion = formatVersion;
            PackageName = packageName ?? string.Empty;
            PackageVersion = packageVersion ?? string.Empty;
            m_Assets = Array.AsReadOnly((AssetEntry[])(assets ?? Array.Empty<AssetEntry>()).Clone());
            m_Bundles = Array.AsReadOnly((BundleEntry[])(bundles ?? Array.Empty<BundleEntry>()).Clone());
            m_RawFiles = Array.AsReadOnly((RawFileEntry[])(rawFiles ?? Array.Empty<RawFileEntry>()).Clone());
            OutputNameStyle = BundleFileNaming.IsDefined(outputNameStyle) ? outputNameStyle : EFileNameStyle.BundleName;
            var files = ReservedFileNames(PackageName, PackageVersion);
            foreach (var bundle in m_Bundles)
                if (bundle != null && !files.Add(bundle.GetFileName(OutputNameStyle)))
                    throw new ArgumentException("包体物理文件冲突: " + bundle.BundleName);
            foreach (var raw in m_RawFiles)
                if (raw != null && !files.Add(raw.FileName))
                    throw new ArgumentException("原生文件物理文件冲突: " + raw.FileName);
            BuildIndices();
        }

        public int FormatVersion { get; }

        public string PackageName { get; }

        public string PackageVersion { get; }

        /// <summary>包体命名样式；旧清单没有该字段时按 BundleName 处理。</summary>
        public EFileNameStyle OutputNameStyle { get; }

        private readonly ReadOnlyCollection<AssetEntry> m_Assets;
        public ReadOnlyCollection<AssetEntry> Assets => m_Assets;

        private readonly ReadOnlyCollection<BundleEntry> m_Bundles;
        public ReadOnlyCollection<BundleEntry> Bundles => m_Bundles;

        /// <summary>原生文件表（v4 起）；旧清单没有该字段时为空数组。</summary>
        private readonly ReadOnlyCollection<RawFileEntry> m_RawFiles;
        public ReadOnlyCollection<RawFileEntry> RawFiles => m_RawFiles;

        /// <summary>重建寻址键、包名与包标识三张索引；包标识默认等于包名。</summary>
        public void BuildIndices()
        {
            m_AssetsByAddress.Clear();
            m_BundlesByName.Clear();
            m_BundlesByIdentifier.Clear();
            m_RawFilesByAddress.Clear();

            for (int i = 0; i < m_Assets.Count; i++)
            {
                AssetEntry asset = m_Assets[i];
                if (asset == null || string.IsNullOrEmpty(asset.Address))
                {
                    continue;
                }

                string key = asset.Address.ToLowerInvariant();
                if (m_AssetsByAddress.ContainsKey(key)) throw new ArgumentException("资源地址重复: " + asset.Address);
                m_AssetsByAddress.Add(key, asset);
            }

            for (int i = 0; i < m_Bundles.Count; i++)
            {
                BundleEntry bundle = m_Bundles[i];
                if (bundle == null || string.IsNullOrEmpty(bundle.BundleName))
                {
                    continue;
                }

                if (m_BundlesByName.ContainsKey(bundle.BundleName)) throw new ArgumentException("包名重复: " + bundle.BundleName);
                m_BundlesByName.Add(bundle.BundleName, bundle);
                m_BundlesByIdentifier[bundle.BundleName] = bundle;
            }

            for (int i = 0; i < m_RawFiles.Count; i++)
            {
                RawFileEntry rawFile = m_RawFiles[i];
                if (rawFile == null || string.IsNullOrEmpty(rawFile.Address))
                {
                    continue;
                }

                string key = rawFile.Address.ToLowerInvariant();
                if (m_RawFilesByAddress.ContainsKey(key))
                {
                    // 同地址只可能命中一个：让另一份静默不可达是构建期错误，不是运行期运气问题。
                    throw new ArgumentException("原生文件地址重复: " + rawFile.Address, nameof(RawFiles));
                }

                m_RawFilesByAddress[key] = rawFile;
            }
        }

        internal static HashSet<string> ReservedFileNames(string packageName, string version)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                PackageFileNaming.GetManifestBinaryFileName(packageName, version),
                PackageFileNaming.GetManifestJsonFileName(packageName, version),
                PackageFileNaming.GetPackageHashFileName(packageName, version),
                PackageFileNaming.GetPackageVersionFileName(packageName),
                PackageFileNaming.GetBuildReportFileName(packageName, version),
                PackageFileNaming.GetSimulateManifestFileName(packageName, version),
                PackageFileNaming.GetRedundancyReportFileName(packageName, version),
                PackageFileNaming.GetCriticalBudgetReportFileName(packageName, version),
            };
        }

        /// <summary>按寻址键查询；输入统一归一为小写。不存在时返回 false 且条目为 null。</summary>
        public bool TryGetAsset(string address, out AssetEntry entry)
        {
            entry = null;
            return !string.IsNullOrEmpty(address) && m_AssetsByAddress.TryGetValue(address.ToLowerInvariant(), out entry);
        }

        /// <summary>按包名查询；不存在时返回 false 且条目为 null。</summary>
        public bool TryGetBundle(string bundleName, out BundleEntry entry)
        {
            entry = null;
            return !string.IsNullOrEmpty(bundleName) && m_BundlesByName.TryGetValue(bundleName, out entry);
        }

        /// <summary>按寻址键查询原生文件；输入统一归一为小写。不存在时返回 false 且条目为 null。</summary>
        public bool TryGetRawFile(string address, out RawFileEntry entry)
        {
            entry = null;
            return !string.IsNullOrEmpty(address) && m_RawFilesByAddress.TryGetValue(address.ToLowerInvariant(), out entry);
        }

        /// <summary>按包标识查询；包标识默认等于包名。不存在时返回 false 且条目为 null。</summary>
        public bool TryGetBundleByIdentifier(string bundleIdentifier, out BundleEntry entry)
        {
            entry = null;
            return !string.IsNullOrEmpty(bundleIdentifier) && m_BundlesByIdentifier.TryGetValue(bundleIdentifier, out entry);
        }
    }
}