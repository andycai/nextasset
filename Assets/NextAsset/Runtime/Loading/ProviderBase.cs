using System;
using System.Collections.Generic;
using NextAsset.Manifest;
using NextAsset.AsyncOperation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NextAsset.Loading
{
    /// <summary>提供者的加载种类：主资源、子资源集合、包内全部资源。</summary>
    public enum ELoadKind
    {
        Asset = 0,
        SubAssets = 1,
        All = 2,
        Scene = 3,
    }

    /// <summary>
    /// 提供者基类：按寻址键共享同一实例，承载句柄引用计数与优先级上报。
    /// 引用归零时通知包加载器，并销毁自身。
    /// </summary>
    public abstract class ProviderBase
    {
        private readonly List<HandleBase> m_Handles = new List<HandleBase>();

        /// <summary>完成通知的快照缓冲：完成回调里可能释放句柄，必须先快照，但不该每次完成都分配。</summary>
        private readonly List<HandleBase> m_HandleBuffer = new List<HandleBase>();
        private bool m_Provided;
        private bool m_Destroyed;

        protected ProviderBase(string address, int priority)
        {
            Address = address ?? string.Empty;
            BasePriority = priority;
        }

        /// <summary>共享键：寻址键。</summary>
        public string Address { get; }

        /// <summary>由资源包维护的复用键；同一复用键只应存在一个提供者。</summary>
        internal string ShareKey { get; set; }

        /// <summary>在资源包活跃集里的位置，只由 ResourcePackage 维护（-1 表示不在集里）。</summary>
        internal int ActiveIndex { get; set; } = -1;

        /// <summary>销毁时通知资源包立刻摘除自身，由 ResourcePackage 设置。</summary>
        internal Action<ProviderBase> Retired { get; set; }

        /// <summary>创建时调用方给出的优先级。</summary>
        public int BasePriority { get; }

        public bool IsDestroyed => m_Destroyed;

        public bool IsSucceeded { get; private set; }

        public bool IsFailed { get; private set; }

        public string Error { get; private set; } = string.Empty;

        /// <summary>是否为已完成（成功或失败）。</summary>
        public bool IsResolved => IsSucceeded || IsFailed;

        /// <summary>关联的包加载器；未关联时为空。</summary>
        internal BundleLoader Loader { get; set; }

        /// <summary>当前引擎请求；完成后保留引用供激活等后续操作使用。</summary>
        internal IEngineRequest Request { get; set; }

        internal IReadOnlyList<HandleBase> Handles => m_Handles;

        /// <summary>归属的资源包；子类构造时设定，包加载与引擎调用都从这里取。</summary>
        protected ResourcePackage Package { get; set; }

        /// <summary>包未关联时收尾；返回 true 表示已处置，调用方不必往下走。</summary>
        protected bool RequirePackage()
        {
            if (Package != null)
            {
                return false;
            }

            MarkFailed("提供者未关联资源包");
            return true;
        }

        /// <summary>
        /// 让条目所属的包先就绪：取（或建）加载器、登记本提供者、透传优先级，再请求连依赖一起加载。
        /// 资源与场景共用这一条路径，否则两条路会在优先级与依赖处理上分叉。
        /// </summary>
        protected void BeginBundleLoad(AssetEntry entry, BundleEntry bundle, Action<BundleLoader, string> onLoaderReady)
        {
            Loader = Package.Cache.GetOrCreate(bundle.BundleName, bundle.GetFileName(Package.Manifest.OutputNameStyle));
            Loader.AddProvider(this);
            Loader.RefreshPriority();
            Package.RequestLoadWithDependencies(Loader, entry, MaxHandlePriority, onLoaderReady);
        }

        /// <summary>
        /// 包加载回调的公共前段：提供者已随全部句柄释放就不再发起无人消费的引擎请求；
        /// 包加载失败则就地收尾。返回 true 表示调用方无需继续。
        /// </summary>
        protected bool SettleLoaderFailure(BundleLoader loader, string loaderError)
        {
            if (IsDestroyed)
            {
                return true;
            }

            if (!string.IsNullOrEmpty(loaderError) || loader == null || loader.IsFailed)
            {
                MarkFailed(!string.IsNullOrEmpty(loaderError)
                    ? loaderError
                    : loader == null ? "包加载器为空" : loader.Error);
                return true;
            }

            return false;
        }

        /// <summary>有效优先级：其全部句柄优先级的最大值，不低于创建优先级。</summary>
        internal int MaxHandlePriority
        {
            get
            {
                int best = BasePriority;
                for (int i = 0; i < m_Handles.Count; i++)
                {
                    if (m_Handles[i].Priority > best)
                    {
                        best = m_Handles[i].Priority;
                    }
                }

                return best;
            }
        }

        internal void AttachHandle(HandleBase handle)
        {
            if (handle == null)
            {
                return;
            }

            if (!m_Handles.Contains(handle))
            {
                m_Handles.Add(handle);
            }

            handle.Provider = this;
            Loader?.RefreshPriority();

            // 提供者已解析时把既有结果补发给迟到句柄：否则共享同一提供者的第二个句柄会永远停在加载中。
            if (IsSucceeded && Request != null)
            {
                ApplyResult(Request);
                MarkSucceeded();
            }
            else if (IsFailed)
            {
                MarkFailed(Error);
            }
        }

        internal void ReleaseHandle(HandleBase handle)
        {
            if (handle == null)
            {
                return;
            }

            m_Handles.Remove(handle);
            if (m_Handles.Count > 0)
            {
                Loader?.RefreshPriority();
                return;
            }

            BundleLoader loader = Loader;
            Loader = null;
            loader?.RemoveProvider(this);
            OnDestroy();
            m_Destroyed = true;

            Action<ProviderBase> retired = Retired;
            Retired = null;
            retired?.Invoke(this);
        }

        /// <summary>开始提供：幂等，只执行一次。</summary>
        internal void Provide()
        {
            if (m_Provided)
            {
                return;
            }

            m_Provided = true;
            OnProvide();
        }

        protected abstract void OnProvide();

        protected virtual void OnDestroy()
        {
        }

        /// <summary>
        /// 把引擎请求的进度同步给全部句柄：包体还没就绪时请求为空，进度保持 0。
        /// 没有这一步，加载界面只能显示 0 或 1，进度条在真机上等于没有。
        /// </summary>
        internal void RefreshProgress()
        {
            if (IsResolved)
            {
                return;
            }

            IEngineRequest request = Request;
            if (request == null)
            {
                return;
            }

            float progress = request.Progress;
            for (int i = 0; i < m_Handles.Count; i++)
            {
                m_Handles[i].SetProgress(progress);
            }
        }

        /// <summary>场景提供者覆写：允许延迟激活。</summary>
        internal virtual void AllowActivation()
        {
        }

        /// <summary>场景提供者覆写：卸载场景。</summary>
        internal virtual void UnloadScene()
        {
        }

        /// <summary>把结果应用到全部关联句柄。</summary>
        protected abstract void ApplyResult(IEngineRequest request);

        /// <summary>
        /// 请求完成时消费结果：未完成返回假；已完成返回真并置成功或失败。
        /// 幂等：重复调用不重复应用结果。
        /// </summary>
        internal bool TryResolveRequest()
        {
            if (IsResolved)
            {
                return true;
            }

            IEngineRequest request = Request;
            if (request == null || !request.IsDone)
            {
                return false;
            }

            if (!request.IsSucceeded)
            {
                MarkFailed(request.Error);
                return true;
            }

            ApplyResult(request);
            MarkSucceeded();
            return true;
        }

        internal void MarkSucceeded()
        {
            IsSucceeded = true;
            IsFailed = false;
            Error = string.Empty;
            NotifyHandles(true, string.Empty);
        }

        internal void MarkFailed(string error)
        {
            IsSucceeded = false;
            IsFailed = true;
            Error = string.IsNullOrEmpty(error) ? "加载失败" : error;
            NotifyHandles(false, Error);
        }

        /// <summary>
        /// 先快照再通知：完成回调里释放句柄会改动 m_Handles。
        /// 解析标志已在调用前置位，所以回调里重入也不会再回到这里（TryResolveRequest 先判 IsResolved）。
        /// </summary>
        private void NotifyHandles(bool succeeded, string error)
        {
            m_HandleBuffer.Clear();
            m_HandleBuffer.AddRange(m_Handles);
            for (int i = 0; i < m_HandleBuffer.Count; i++)
            {
                if (succeeded)
                {
                    m_HandleBuffer[i].MarkSucceeded();
                }
                else
                {
                    m_HandleBuffer[i].MarkFailed(error);
                }
            }

            m_HandleBuffer.Clear();
        }
    }

    /// <summary>单资源、子资源与全部资源共用的提供者。</summary>
    public sealed class AssetProvider : ProviderBase
    {
        private readonly ELoadKind m_Kind;
        private readonly Type m_AssetType;
        private string m_AssetPath = string.Empty;

        public AssetProvider(ResourcePackage package, string address, ELoadKind kind, Type assetType, int priority)
            : base(address, priority)
        {
            Package = package;
            m_Kind = kind;
            m_AssetType = assetType;
        }

        protected override void OnProvide()
        {
            if (RequirePackage())
            {
                return;
            }

            if (!Package.TryResolveEntry(Address, out AssetEntry entry, out BundleEntry bundle, out string error))
            {
                MarkFailed(error);
                return;
            }

            m_AssetPath = entry.AssetPath;
            BeginBundleLoad(entry, bundle, OnLoaderReady);
        }

        private void OnLoaderReady(BundleLoader loader, string loaderError)
        {
            if (SettleLoaderFailure(loader, loaderError))
            {
                return;
            }

            if (!Package.Engine.TryResolveLoadName(Address, m_AssetPath, out string loadName))
            {
                MarkFailed("无法解析包内加载名: " + Address);
                return;
            }

            int priority = MaxHandlePriority;
            Request = m_Kind == ELoadKind.Asset
                ? Package.Engine.LoadAsset(loader.BundleRequest, loadName, m_AssetType, priority)
                : m_Kind == ELoadKind.All
                    ? Package.Engine.LoadAll(loader.BundleRequest, loadName, m_AssetType, priority)
                    : Package.Engine.LoadSubAssets(loader.BundleRequest, loadName, m_AssetType, priority);

            TryResolveRequest();
        }

        protected override void ApplyResult(IEngineRequest request)
        {
            for (int i = 0; i < Handles.Count; i++)
            {
                HandleBase handle = Handles[i];
                if (handle is AssetHandle asset)
                {
                    asset.Asset = request.Result;
                }
                else if (handle is SubAssetsHandle sub)
                {
                    sub.SubAssets = request.AllResults;
                }
                else if (handle is AllAssetsHandle all)
                {
                    all.AllAssets = request.AllResults;
                }
            }
        }
    }

    /// <summary>场景提供者：延迟激活与卸载。</summary>
    public sealed class SceneProvider : ProviderBase
    {
        private readonly LoadSceneMode m_Mode;
        private readonly AssetEntry m_Entry;
        private bool m_AllowActivation;
        private string m_ScenePath = string.Empty;

        public SceneProvider(
            ResourcePackage package,
            string address,
            AssetEntry entry,
            LoadSceneMode mode,
            bool allowActivation,
            int priority)
            : base(address, priority)
        {
            Package = package;
            m_Entry = entry;
            m_ScenePath = entry != null ? entry.AssetPath : string.Empty;
            m_Mode = mode;
            m_AllowActivation = allowActivation;
        }

        public string ScenePath => m_ScenePath;

        protected override void OnProvide()
        {
            if (RequirePackage())
            {
                return;
            }

            if (m_Entry == null || string.IsNullOrEmpty(m_ScenePath))
            {
                MarkFailed("场景条目缺少包内加载键");
                return;
            }

            // 场景与普通资源一样必须先加载它所在的包：否则包体里的场景资产根本不会被引擎认识，
            // 场景加载会退化成「按名字碰运气」。编辑器模拟下该包为空包，加载器立即就绪。
            BundleEntry bundleEntry = Package.Manifest != null
                && m_Entry.BundleIndex >= 0
                && m_Entry.BundleIndex < Package.Manifest.Bundles.Count
                    ? Package.Manifest.Bundles[m_Entry.BundleIndex]
                    : null;

            if (bundleEntry == null)
            {
                MarkFailed("场景条目的所属包下标无效: " + m_Entry.BundleIndex);
                return;
            }

            BeginBundleLoad(m_Entry, bundleEntry, OnLoaderReady);
        }

        private void OnLoaderReady(BundleLoader loader, string loaderError)
        {
            if (SettleLoaderFailure(loader, loaderError))
            {
                return;
            }

            Request = Package.Engine.LoadScene(m_ScenePath, m_Mode, MaxHandlePriority);
            if (!m_AllowActivation)
            {
                Request.AllowSceneActivation = false;
            }

            TryResolveRequest();
        }

        internal override void AllowActivation()
        {
            m_AllowActivation = true;
            if (Request != null)
            {
                Request.AllowSceneActivation = true;
            }

            for (int i = 0; i < Handles.Count; i++)
            {
                if (Handles[i] is SceneHandle scene)
                {
                    scene.IsActivated = true;
                }
            }
        }

        internal override void UnloadScene()
        {
            // 同一场景地址的多个句柄共享本提供者：还有别的句柄在用时不得卸载场景，
            // 否则幸存句柄会停在「状态有效、场景已卸载」的矛盾态。最后一个句柄走 OnDestroy。
            if (Handles.Count > 1)
            {
                return;
            }

            ReleaseSceneRequest();
        }

        protected override void OnDestroy() => ReleaseSceneRequest();

        private void ReleaseSceneRequest()
        {
            var request = Request;
            if (request == null) return;
            Request = null;
            // 场景请求不能取消：解除 0.9 激活屏障，完成后卸载，不能卡住引擎队列。
            request.AllowSceneActivation = true;
            if (request.IsDone) Package.Engine.UnloadScene(request.Scene);
            else if (request.NativeOperation != null)
                request.NativeOperation.completed += _ => Package.Engine.UnloadScene(request.Scene);
            else AsyncOperationSystem.Submit(new DrainEngineRequest(request, () => Package.Engine.UnloadScene(request.Scene)));
        }

        protected override void ApplyResult(IEngineRequest request)
        {
            for (int i = 0; i < Handles.Count; i++)
            {
                if (Handles[i] is SceneHandle handle)
                {
                    handle.Scene = request.Scene;
                    handle.NativeOperation = request.NativeOperation;
                    handle.IsActivated = m_AllowActivation;
                }
            }
        }
    }
}
