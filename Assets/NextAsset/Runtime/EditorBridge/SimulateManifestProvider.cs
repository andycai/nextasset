using System;
using System.Collections.Generic;
using System.IO;

namespace NextAsset.EditorBridge
{
    /// <summary>运行期编辑器模拟清单提供者：仅在编辑器模拟模式下按包名读取缓存并校验时间戳。</summary>
    public sealed class SimulateManifestProvider
    {
        private readonly bool m_IsEditorSimulateMode;
        private readonly string m_CacheDirectory;
        private readonly Func<string, long> m_TimestampProvider;

        public SimulateManifestProvider(
            bool isEditorSimulateMode,
            string cacheDirectory,
            Func<string, long> timestampProvider)
        {
            m_IsEditorSimulateMode = isEditorSimulateMode;
            m_CacheDirectory = cacheDirectory ?? string.Empty;
            m_TimestampProvider = timestampProvider ?? (path => 0L);
        }

        public bool IsEditorSimulateMode => m_IsEditorSimulateMode;

        /// <summary>非编辑器模拟模式、缓存缺失或时间戳失效时返回失败，由加载切片决定回退行为。</summary>
        public bool TryGetManifest(string bundleName, out byte[] manifestBytes)
        {
            manifestBytes = null;
            if (!m_IsEditorSimulateMode || string.IsNullOrEmpty(bundleName))
            {
                return false;
            }

            string filePath = Path.Combine(m_CacheDirectory, SimulateManifestCacheFormat.GetFileName(bundleName));
            if (!File.Exists(filePath))
            {
                return false;
            }

            if (!SimulateManifestCacheFormat.TryRead(
                    File.ReadAllBytes(filePath),
                    out string cachedName,
                    out byte[] cachedManifest,
                    out List<KeyValuePair<string, long>> stamps,
                    out _)
                || !string.Equals(cachedName, bundleName, StringComparison.Ordinal)
                || !SimulateManifestCacheFormat.IsFresh(stamps, m_TimestampProvider))
            {
                return false;
            }

            manifestBytes = cachedManifest;
            return true;
        }
    }
}
