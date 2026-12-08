using System;
using System.Collections.Generic;
using NextAsset.AsyncOperation;

namespace NextAsset.Loading
{
    /// <summary>
    /// 包加载器：一个包文件对应一个实例，承载提供者引用计数、有效优先级与延迟卸载时间点。
    /// 有效优先级取其全部关联提供者的最大值，并继承依赖它的加载器的有效优先级。
    /// </summary>
    public sealed class BundleLoader
    {
        private readonly List<ProviderBase> m_Providers = new List<ProviderBase>();
        private readonly List<BundleLoader> m_Dependents = new List<BundleLoader>();

        public BundleLoader(string bundleName, string fileName = null)
        {
            BundleName = bundleName ?? string.Empty;
            FileName = string.IsNullOrEmpty(fileName) ? BundleName : fileName;
        }

        public string BundleName { get; }

        /// <summary>磁盘上的物理文件名（由清单的命名样式派生）；读取包体按它定位，包名只作逻辑标识。</summary>
        public string FileName { get; }

        /// <summary>被多少个提供者引用。</summary>
        public int ProviderCount => m_Providers.Count;

        /// <summary>有多少个其他包依赖本包：依赖方在用，本包就不得回收。</summary>
        public int DependentCount => m_Dependents.Count;

        public bool IsLoaded { get; internal set; }

        /// <summary>
        /// 在途包加载操作数：大于零时包体尚未交给加载器，此时卸载只会让加载完成后再把加载器复活，
        /// 因此回收路径必须先跳过本包。
        /// </summary>
        public int InFlightLoads { get; private set; }

        /// <summary>
        /// 是否"还有人要用"：提供者、依赖方、在途加载任一非零即不得回收。
        /// 回收路径只看这一个判定，避免三处各写一遍同样的条件而各自漂移。
        /// </summary>
        public bool IsInUse => ProviderCount > 0 || DependentCount > 0 || InFlightLoads > 0;

        public bool IsFailed { get; internal set; }

        public bool IsUnloaded { get; internal set; }

        public string Error { get; internal set; } = string.Empty;

        /// <summary>实际解析次数：每次从来源读取并创建包体加一。</summary>
        public int ParseCount { get; internal set; }

        /// <summary>有效优先级：提供者与依赖方优先级的最大值。</summary>
        public int EffectivePriority { get; private set; }

        /// <summary>共享工作登记表；由包缓存注入，用于把有效优先级变化同步给调度器。</summary>
        internal SharedWorkRegistry Registry { get; set; }

        /// <summary>延迟卸载到期时间；正无穷表示未安排卸载。</summary>
        public double UnloadAt { get; internal set; } = double.PositiveInfinity;

        /// <summary>
        /// 包创建请求；资源加载必须把它交给引擎，包就绪判定与包体释放都依赖它。
        /// 卸载时置空，避免资源加载用上已释放的包体。
        /// </summary>
        internal IEngineRequest BundleRequest { get; set; }

        /// <summary>等待本包加载完成的回调；为空表示没有在途加载。</summary>
        internal List<Action<BundleLoader, string>> Waiting { get; set; }

        internal void AddInFlightLoad()
        {
            InFlightLoads++;
        }

        internal void RemoveInFlightLoad()
        {
            if (InFlightLoads > 0)
            {
                InFlightLoads--;
            }
        }

        internal void AddProvider(ProviderBase provider)
        {
            if (provider == null || m_Providers.Contains(provider))
            {
                return;
            }

            m_Providers.Add(provider);
            UnloadAt = double.PositiveInfinity;
            RefreshPriority();
        }

        internal void RemoveProvider(ProviderBase provider)
        {
            if (provider == null)
            {
                return;
            }

            m_Providers.Remove(provider);
            RefreshPriority();
        }

        internal void AddDependent(BundleLoader dependent)
        {
            if (dependent == null || ReferenceEquals(dependent, this) || m_Dependents.Contains(dependent))
            {
                return;
            }

            m_Dependents.Add(dependent);
            RefreshPriority();
        }

        /// <summary>解除依赖边：依赖方卸载后必须调用，否则依赖集合与继承优先级会永久累积。</summary>
        internal void RemoveDependent(BundleLoader dependent)
        {
            if (dependent == null)
            {
                return;
            }

            m_Dependents.Remove(dependent);
            RefreshPriority();
        }

        /// <summary>重算有效优先级：取全部提供者与依赖方的最大值。</summary>
        internal int RefreshPriority()
        {
            int best = int.MinValue;
            for (int i = 0; i < m_Providers.Count; i++)
            {
                best = Math.Max(best, m_Providers[i].MaxHandlePriority);
            }

            for (int i = 0; i < m_Dependents.Count; i++)
            {
                best = Math.Max(best, m_Dependents[i].EffectivePriority);
            }

            if (best != int.MinValue)
            {
                EffectivePriority = best;
                if (Registry != null && !string.IsNullOrEmpty(BundleName)) { Registry.RegisterRequester(BundleName, this, best); }
            }

            return EffectivePriority;
        }
    }
}
