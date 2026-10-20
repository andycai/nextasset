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
        internal SharedWorkRegistry Registry { get; set; }

        public BundleCache(
            IAssetEngine engine,
            IFileAccess readOnly,
            IFileAccess writable,
            LoadingSettings settings,
            Func<double> timeProvider = null,
            bool skipPayloadRead = false)
        {
            Engine = engine;
            ReadOnly = readOnly;
            Writable = writable;
            m_Settings = settings ?? LoadingSettings.Default;
            m_Time = timeProvider ?? DefaultTime;
            SkipPayloadRead = skipPayloadRead;
        }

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

        /// <summary>按包名从可写来源优先、只读来源兜底读取包体字节。</summary>
        internal bool TryReadPayload(string bundleName, out byte[] payload, out string error)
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
