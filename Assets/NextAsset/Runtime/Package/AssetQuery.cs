using System;

namespace NextAsset.Loading
{
    /// <summary>
    /// 寻址键查询结果。YooAsset 的 <c>AssetInfo</c> 门面只读，这里保持同样的只读语义：
    /// 调用方拿它做预检（资源是否存在、属于哪个包），而不是拿它改清单。
    /// </summary>
    public readonly struct AssetInfo
    {
        public AssetInfo(string address, string assetPath, string assetName, string bundleName, int bundleIndex)
        {
            Address = address;
            AssetPath = assetPath;
            AssetName = assetName;
            BundleName = bundleName;
            BundleIndex = bundleIndex;
            IsValid = true;
        }

        /// <summary>查询不到时返回 false 的实例；其余字段为空。</summary>
        public bool IsValid { get; }

        public string Address { get; }

        public string AssetPath { get; }

        public string AssetName { get; }

        public string BundleName { get; }

        public int BundleIndex { get; }
    }

    /// <summary>包级详情：包名、版本与清单规模，供游戏内调试面板与日志使用。</summary>
    public readonly struct PackageDetails
    {
        public PackageDetails(string packageName, string packageVersion, int assetCount, int bundleCount)
        {
            PackageName = packageName;
            PackageVersion = packageVersion;
            AssetCount = assetCount;
            BundleCount = bundleCount;
        }

        public string PackageName { get; }

        public string PackageVersion { get; }

        public int AssetCount { get; }

        public int BundleCount { get; }
    }
}
