using System;
using System.Collections.Generic;

namespace NextAsset.Manifest
{
    /// <summary>清单容器：格式版本、包名、包版本、资源数组与包数组，并建立三张运行时索引。</summary>
    public sealed class PackageManifest
    {
        /// <summary>当前实现支持的格式版本；读取到更高版本一律失败。</summary>
        public const int CurrentFormatVersion = 1;

        private readonly Dictionary<string, AssetEntry> m_AssetsByAddress = new Dictionary<string, AssetEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, BundleEntry> m_BundlesByName = new Dictionary<string, BundleEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, BundleEntry> m_BundlesByIdentifier = new Dictionary<string, BundleEntry>(StringComparer.Ordinal);

        public PackageManifest(int formatVersion, string packageName, string packageVersion, AssetEntry[] assets, BundleEntry[] bundles)
        {
            FormatVersion = formatVersion;
            PackageName = packageName ?? string.Empty;
            PackageVersion = packageVersion ?? string.Empty;
            Assets = assets ?? Array.Empty<AssetEntry>();
            Bundles = bundles ?? Array.Empty<BundleEntry>();
            BuildIndices();
        }

        public int FormatVersion { get; }

        public string PackageName { get; }

        public string PackageVersion { get; }

        public AssetEntry[] Assets { get; }

        public BundleEntry[] Bundles { get; }

        /// <summary>重建寻址键、包名与包标识三张索引；包标识默认等于包名。</summary>
        public void BuildIndices()
        {
            m_AssetsByAddress.Clear();
            m_BundlesByName.Clear();
            m_BundlesByIdentifier.Clear();

            for (int i = 0; i < Assets.Length; i++)
            {
                AssetEntry asset = Assets[i];
                if (asset == null || string.IsNullOrEmpty(asset.Address))
                {
                    continue;
                }

                m_AssetsByAddress[asset.Address.ToLowerInvariant()] = asset;
            }

            for (int i = 0; i < Bundles.Length; i++)
            {
                BundleEntry bundle = Bundles[i];
                if (bundle == null || string.IsNullOrEmpty(bundle.BundleName))
                {
                    continue;
                }

                m_BundlesByName[bundle.BundleName] = bundle;
                m_BundlesByIdentifier[bundle.BundleName] = bundle;
            }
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

        /// <summary>按包标识查询；包标识默认等于包名。不存在时返回 false 且条目为 null。</summary>
        public bool TryGetBundleByIdentifier(string bundleIdentifier, out BundleEntry entry)
        {
            entry = null;
            return !string.IsNullOrEmpty(bundleIdentifier) && m_BundlesByIdentifier.TryGetValue(bundleIdentifier, out entry);
        }
    }
}
