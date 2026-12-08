using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;

namespace NextAsset.Manifest
{
    /// <summary>清单容器：格式版本、包名、包版本、包体命名样式、资源数组与包数组，并建立运行时索引。</summary>
    public sealed class PackageManifest
    {
        /// <summary>当前实现写出、且读取端唯一接受的格式版本；读到其它版本一律失败。</summary>
        public const int CurrentFormatVersion = 5;

        private readonly Dictionary<string, AssetEntry> m_AssetsByAddress = new Dictionary<string, AssetEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, BundleEntry> m_BundlesByName = new Dictionary<string, BundleEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, BundleEntry> m_BundlesByIdentifier = new Dictionary<string, BundleEntry>(StringComparer.Ordinal);

        public PackageManifest(
            int formatVersion,
            string packageName,
            string packageVersion,
            AssetEntry[] assets,
            BundleEntry[] bundles,
            EFileNameStyle outputNameStyle = EFileNameStyle.BundleName)
        {
            if (formatVersion != CurrentFormatVersion)
            {
                throw new ArgumentException(
                    "清单格式版本必须是 " + CurrentFormatVersion + "，收到 " + formatVersion, nameof(formatVersion));
            }

            FormatVersion = formatVersion;
            PackageName = packageName ?? string.Empty;
            PackageVersion = packageVersion ?? string.Empty;
            m_Assets = Array.AsReadOnly((AssetEntry[])(assets ?? Array.Empty<AssetEntry>()).Clone());
            m_Bundles = Array.AsReadOnly((BundleEntry[])(bundles ?? Array.Empty<BundleEntry>()).Clone());
            OutputNameStyle = BundleFileNaming.IsDefined(outputNameStyle) ? outputNameStyle : EFileNameStyle.BundleName;
            var files = ReservedFileNames(PackageName, PackageVersion);
            foreach (var bundle in m_Bundles)
                if (bundle != null && !files.Add(bundle.GetFileName(OutputNameStyle)))
                    throw new ArgumentException("包体物理文件冲突: " + bundle.BundleName);
            BuildIndices();
        }

        public int FormatVersion { get; }

        public string PackageName { get; }

        public string PackageVersion { get; }

        /// <summary>包体命名样式，决定运行期派生出的包体文件名。</summary>
        public EFileNameStyle OutputNameStyle { get; }

        private readonly ReadOnlyCollection<AssetEntry> m_Assets;
        public ReadOnlyCollection<AssetEntry> Assets => m_Assets;

        private readonly ReadOnlyCollection<BundleEntry> m_Bundles;
        public ReadOnlyCollection<BundleEntry> Bundles => m_Bundles;

        /// <summary>重建寻址键、包名与包标识三张索引；包标识默认等于包名。</summary>
        public void BuildIndices()
        {
            m_AssetsByAddress.Clear();
            m_BundlesByName.Clear();
            m_BundlesByIdentifier.Clear();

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
            if (string.IsNullOrEmpty(address))
            {
                return false;
            }

            // 快路径：生成的地址本身就是小写，直接命中就不必再造一个副本。
            // 慢路径保留原来的 ToLowerInvariant 语义，大小写折叠规则一行未改。
            if (m_AssetsByAddress.TryGetValue(address, out entry))
            {
                return true;
            }

            return m_AssetsByAddress.TryGetValue(address.ToLowerInvariant(), out entry);
        }

        /// <summary>按包名查询；不存在时返回 false 且条目为 null。</summary>
        public bool TryGetBundle(string bundleName, out BundleEntry entry)
        {
            entry = null;
            return !string.IsNullOrEmpty(bundleName) && m_BundlesByName.TryGetValue(bundleName, out entry);
        }

        /// <summary>按包标识查询；包标识默认等于包名。不存在时返回 false 且条目为 null。</summary>
        public bool TryGetBundleByIdentifier(string bundleIdentifier, out BundleEntry entry)
        {
            entry = null;
            return !string.IsNullOrEmpty(bundleIdentifier) && m_BundlesByIdentifier.TryGetValue(bundleIdentifier, out entry);
        }
    }
}