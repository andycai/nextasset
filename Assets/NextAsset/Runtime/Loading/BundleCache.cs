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

        /// <summary>
        /// 字节供给端口：默认由本地文件来源同步读取；WebGL 与小游戏平台注入异步 URL 读取。
        /// 把它放在缓存上而不是来源里，是因为「同步读文件」与「异步取 URL」在这两类平台上是同一件事的两面。
        /// </summary>
        internal IBundlePayloadProvider PayloadProvider { get; set; }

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
            PayloadProvider = new FileAccessPayloadProvider(readOnly, writable);
        }

        /// <summary>当前挂载的包解密器；为空表示包体按原样读取。</summary>
        internal IBundleDecryptor Decryptor => m_Decryptor;

        /// <summary>为真时不读取包体字节（编辑器模拟模式不产生也不读取包体文件）。</summary>
        internal bool SkipPayloadRead { get; }

        /// <summary>
        /// 磁盘上的文件是否就是引擎可用的明文：挂了任何解密器都必须先解出字节，不能把密文路径交出去。
        /// </summary>
        internal bool CanReadPayloadDirectly => m_Decryptor == null;

        internal IAssetEngine Engine { get; }

        internal IFileAccess ReadOnly { get; }

        internal IFileAccess Writable { get; }

        /// <summary>从来源取用包体的次数：读出字节，或把物理路径交给引擎按路径读。</summary>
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
        /// 解密唯一入口：把原始字节变成可交给引擎的明文。所有来源都必须经过这里，
        /// 否则「构建期加密、运行期漏配解密」只会在某些来源上表现为包创建失败。
        /// </summary>
        internal bool TryDecryptPayload(string bundleName, byte[] raw, out byte[] payload, out string error)
        {
            payload = raw;
            error = string.Empty;
            if (m_Decryptor == null || raw == null)
            {
                return raw != null;
            }

            if (m_Decryptor.TryDecrypt(bundleName, raw, out byte[] plain, out string decryptError) && plain != null)
            {
                payload = plain;
                return true;
            }

            payload = null;
            error = "包解密失败（" + bundleName + "）："
                + (string.IsNullOrEmpty(decryptError) ? "解密器未返回明文" : decryptError);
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

                if (loader.IsInUse)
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

        /// <summary>
        /// 释放全部包体，返回被释放的加载器个数。
        /// 与 <see cref="ForceUnloadUnused"/> 的区别是它不看重引用计数：调用方必须已经释放全部句柄
        /// （销毁包、清理缓存都是这种场景），否则在用资源会变成悬空引用。
        /// </summary>
        internal int ReleaseAll()
        {
            int released = 0;
            for (int i = 0; i < m_Order.Count; i++)
            {
                BundleLoader loader = m_Order[i];
                if (loader.IsUnloaded)
                {
                    continue;
                }

                Unload(loader);
                released++;
            }

            return released;
        }

        /// <summary>当前已加载（未卸载）的包体文件名集合。</summary>
        internal HashSet<string> LoadedFileNames()
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < m_Order.Count; i++)
            {
                BundleLoader loader = m_Order[i];
                if (!loader.IsUnloaded)
                {
                    names.Add(loader.FileName);
                }
            }

            return names;
        }

        /// <summary>
        /// 按包名集合释放：与 <see cref="ReleaseAll"/> 不同，它不碰集合外的包，且跳过仍在用的项。
        /// 用于「按标签/地址清理缓存」——在用资源被抽走会变成悬空引用。
        /// </summary>
        internal int ReleaseMatching(HashSet<string> bundleNames)
        {
            if (bundleNames == null || bundleNames.Count == 0)
            {
                return 0;
            }

            int released = 0;
            for (int i = 0; i < m_Order.Count; i++)
            {
                BundleLoader loader = m_Order[i];
                if (loader.IsUnloaded || loader.IsInUse || !bundleNames.Contains(loader.BundleName))
                {
                    continue;
                }

                Unload(loader);
                released++;
            }

            return released;
        }

        /// <summary>强制清理：无视时间窗回收全部引用计数为零的包，返回回收个数。</summary>
        public int ForceUnloadUnused()
        {
            int unloaded = 0;
            for (int i = 0; i < m_Order.Count; i++)
            {
                BundleLoader loader = m_Order[i];
                if (loader.IsUnloaded || loader.IsInUse)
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
                if (!m_Order[i].IsUnloaded && !m_Order[i].IsInUse)
                {
                    m_Order[i].UnloadAt = 0.0;
                }
            }

            ForceUnloadUnused();
        }

        private void Unload(BundleLoader loader)
        {
            if (loader.InFlightLoads > 0)
            {
                // 在途加载期间包体还没交给加载器：现在卸载只清托管标志，加载完成后会被重新挂上。
                return;
            }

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
