using System;
using System.Collections.ObjectModel;

namespace NextAsset.Manifest
{
    /// <summary>
    /// 资源条目：对外寻址键、所属包下标、包内加载键、展示名与依赖包下标集合。
    /// <para>
    /// <see cref="AssetPath"/> 是包内加载键，必须是引擎能识别的唯一键：真机清单里它是包内完整的资源路径（小写），
    /// 编辑器模拟清单里它是工程路径。它不能退化成文件名——同一个包里允许存在两个同名资源，
    /// 引擎用文件名加载时只返回其中一个，另一个寻址键会静默拿到错误的对象。
    /// </para>
    /// <see cref="AssetName"/> 只用于展示与排查，不参与加载。
    /// </summary>
    public sealed class AssetEntry
    {
        /// <summary>包内加载键与展示名相同的调用方（编辑器模拟、测试）：加载键取展示名。</summary>
        public AssetEntry(string address, int bundleIndex, string assetName, int[] dependencyBundleIndices)
            : this(address, bundleIndex, assetName, assetName, dependencyBundleIndices)
        {
        }

        public AssetEntry(
            string address,
            int bundleIndex,
            string assetName,
            string assetPath,
            int[] dependencyBundleIndices)
        {
            Address = address ?? throw new ArgumentNullException(nameof(address));
            BundleIndex = bundleIndex;
            AssetName = assetName ?? throw new ArgumentNullException(nameof(assetName));
            AssetPath = string.IsNullOrEmpty(assetPath) ? AssetName : assetPath;
            m_DependencyBundleIndices = Array.AsReadOnly((int[])(dependencyBundleIndices ?? Array.Empty<int>()).Clone());
        }

        public string Address { get; }

        public int BundleIndex { get; }

        /// <summary>展示名：资源文件名，只用于排查与日志。</summary>
        public string AssetName { get; }

        /// <summary>包内加载键：真机为包内完整资源路径（小写），编辑器模拟为工程路径。</summary>
        public string AssetPath { get; }

        private readonly ReadOnlyCollection<int> m_DependencyBundleIndices;
        public ReadOnlyCollection<int> DependencyBundleIndices => m_DependencyBundleIndices;
    }
}
