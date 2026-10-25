using System;
using System.Collections.Generic;
using NextAsset.AsyncOperation;
using NextAsset.FileAccess;

namespace NextAsset.Loading
{
    /// <summary>
    /// 包加载器集合与延迟卸载队列。
    /// 提供者引用归零后进入待卸载状态，超过时间窗由 Tick 回收；强制清理与切场景通知无视时间窗。
    /// </summary>
    public sealed class BundleCache
    {
        private readonly Dictionary<string, BundleLoader> m_Loaders = new Dictionary<string, BundleLoader>(StringComparer.Ordinal);
        private readonly List<BundleLoader> m_Order = new List<BundleLoader>();
        private readonly LoadingSettings m_Settings;
        private readonly Func<double> m_Time;
        private readonly IBundleDecryptor m_Decryptor;
        internal SharedWorkRegistry Registry { get; set; }

        public BundleCache(
            IAssetEngine engine,
            IFileAccess readOnly,
            IFileAccess writable,
            LoadingSettings settings,
            Func<double> timeProvider = null,
            bool skipPayloadRead = false,
            IBundleDecryptor decryptor = null)
        {
            Engine = engine;
            ReadOnly = readOnly;
            Writable = writable;
            m_Settings = settings ?? LoadingSettings.Default;
            m_Time = timeProvider ?? DefaultTime;
            SkipPayloadRead = skipPayloadRead;
            m_Decryptor = decryptor;
        }

        /// <summary>当前挂载的包解密器；为空表示包体按原样读取。</summary>
        internal IBundleDecryptor Decryptor => m_Decryptor;

        /// <summary>为真时不读取包体字节（编辑器模拟模式不产生也不读取包体文件）。</summary>
        internal bool SkipPayloadRead { get; }

        internal IAssetEngine Engine { get; }

        internal IFileAccess ReadOnly { get; }

        internal IFileAccess Writable { get; }

        /// <summary>从来源读取包体字节的次数。</summary>
        public int DiskReadCount { get; private set; }

        /// <summary>所属资源包是否已销毁；为真时在途加载操作不得复活加载器。</summary>
        internal bool IsDestroyed { get; private set; }

        internal void MarkDestroyed()
        {
            IsDestroyed = true;
        }

        public IReadOnlyList<BundleLoader> Loaders => m_Order;

        public BundleLoader GetOrCreate(string bundleName, string fileName = null)
        {
            string name = bundleName ?? string.Empty;
            if (m_Loaders.TryGetValue(name, out BundleLoader existing))
            {
                return existing;
            }

            var loader = new BundleLoader(name, fileName);
            loader.Registry = Registry;
            m_Loaders[name] = loader;
            m_Order.Add(loader);
            return loader;
        }

        /// <summary>
        /// 按包名从可写来源优先、只读来源兜底读取包体字节，再在唯一入口处解密。
        /// 解密放在这里而不是各来源里：内置、沙盒、平台与编辑器来源都必须走同一处，
        /// 否则「构建期加密、运行期漏配解密」只会在某些来源上表现为包创建失败。
        /// </summary>
        internal bool TryReadPayload(string bundleName, out byte[] payload, out string error)
        {
            payload = null;
            error = string.Empty;

            if (!TryReadRawPayload(bundleName, out byte[] raw, out error))
            {
                return false;
            }

            if (m_Decryptor == null)
            {
                payload = raw;
                return true;
            }

            if (m_Decryptor.TryDecrypt(bundleName, raw, out payload, out string decryptError) && payload != null)
            {
                return true;
            }

            payload = null;
            error = "包解密失败（" + bundleName + "）："
                + (string.IsNullOrEmpty(decryptError) ? "解密器未返回明文" : decryptError);
            return false;
        }

        private bool TryReadRawPayload(string bundleName, out byte[] payload, out string error)
        {
            payload = null;
            error = string.Empty;

            if (Writable != null)
            {
                FileAccessResult<byte[]> writable = Writable.ReadAllBytes(bundleName);
                if (writable.Success && writable.Value != null)
                {
                    payload = writable.Value;
                    return true;
                }
            }

            if (ReadOnly != null)
            {
                FileAccessResult<byte[]> readOnly = ReadOnly.ReadAllBytes(bundleName);
                if (readOnly.Success && readOnly.Value != null)
                {
                    payload = readOnly.Value;
                    return true;
                }
            }

            error = "包体不存在: " + bundleName;
            return false;
        }

        /// <summary>
        /// 查询包体在本地（可写来源优先、只读来源兜底）的实际大小，供「还差多少字节」估算。
        /// 只查存在性与大小，不读内容。
        /// </summary>
        internal bool WritableExistsOrReadable(string fileName, out long size)
        {
            size = 0L;
            if (string.IsNullOrEmpty(fileName))
            {
                return false;
            }

            if (TryGetSizeOf(Writable, fileName, out size))
            {
                return true;
            }

            return TryGetSizeOf(ReadOnly, fileName, out size);
        }

        private static bool TryGetSizeOf(IFileAccess access, string fileName, out long size)
        {
            size = 0L;
            if (access == null || !access.Exists(fileName))
            {
                return false;
            }

            FileAccessResult<long> result = access.GetSize(fileName);
            if (!result.Success)
            {
                return false;
            }

            size = result.Value;
            return true;
        }

        internal void MarkDiskRead()
        {
            DiskReadCount++;
        }

        /// <summary>推进延迟卸载：超窗项被回收，返回回收个数。</summary>
        public int Tick()
        {
            double now = m_Time();
            int unloaded = 0;
            for (int i = 0; i < m_Order.Count; i++)
            {
                BundleLoader loader = m_Order[i];
                if (loader.IsUnloaded)
                {
                    continue;
                }

                if (loader.ProviderCount > 0)
                {
                    loader.UnloadAt = double.PositiveInfinity;
                    continue;
                }

                if (double.IsPositiveInfinity(loader.UnloadAt))
                {
                    loader.UnloadAt = now + m_Settings.UnloadDelaySeconds;
                }

                if (now >= loader.UnloadAt)
                {
                    Unload(loader);
                    unloaded++;
                }
            }

            return unloaded;
        }

        /// <summary>强制清理：无视时间窗回收全部引用计数为零的包，返回回收个数。</summary>
        public int ForceUnloadUnused()
        {
            int unloaded = 0;
            for (int i = 0; i < m_Order.Count; i++)
            {
                BundleLoader loader = m_Order[i];
                if (loader.IsUnloaded || loader.ProviderCount > 0)
                {
                    continue;
                }

                Unload(loader);
                unloaded++;
            }

            return unloaded;
        }

        /// <summary>收到切场景通知：时间窗收紧为零并立即回收已归零项。</summary>
        public void OnSceneUnloaded()
        {
            for (int i = 0; i < m_Order.Count; i++)
            {
                if (!m_Order[i].IsUnloaded && m_Order[i].ProviderCount == 0)
                {
                    m_Order[i].UnloadAt = 0.0;
                }
            }

            ForceUnloadUnused();
        }

        private void Unload(BundleLoader loader)
        {
            // 真正释放本机包体：只清托管标志不会回收 AssetBundle 及其已加载资源的内存。
            IEngineRequest bundleRequest = loader.BundleRequest;
            loader.BundleRequest = null;
            if (bundleRequest != null)
            {
                Engine.UnloadBundle(bundleRequest);
            }

            // 依赖边随依赖方卸载而解除，避免依赖集合与继承优先级永久累积。
            for (int i = 0; i < m_Order.Count; i++)
            {
                if (!ReferenceEquals(m_Order[i], loader))
                {
                    m_Order[i].RemoveDependent(loader);
                }
            }

            loader.IsUnloaded = true;
            loader.IsLoaded = false;
            loader.IsFailed = false;
            loader.Error = string.Empty;
            loader.UnloadAt = double.PositiveInfinity;
            Registry?.ReleaseRequester(loader.BundleName, loader);
        }

        private static double DefaultTime()
        {
            return UnityEngine.Time.realtimeSinceStartupAsDouble;
        }
    }
}
