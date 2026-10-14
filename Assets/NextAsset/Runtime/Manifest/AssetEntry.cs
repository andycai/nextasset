using System;

namespace NextAsset.Manifest
{
    /// <summary>资源条目：对外寻址键、所属包下标、包内加载名与依赖包下标集合；真机清单不携带资源工程路径。</summary>
    public sealed class AssetEntry
    {
        public AssetEntry(string address, int bundleIndex, string assetName, int[] dependencyBundleIndices)
        {
            Address = address ?? throw new ArgumentNullException(nameof(address));
            BundleIndex = bundleIndex;
            AssetName = assetName ?? throw new ArgumentNullException(nameof(assetName));
            DependencyBundleIndices = dependencyBundleIndices ?? Array.Empty<int>();
        }

        public string Address { get; }

        public int BundleIndex { get; }

        public string AssetName { get; }

        public int[] DependencyBundleIndices { get; }
    }
}
