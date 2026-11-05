using NextAsset.AsyncOperation;

namespace NextAsset.Loading
{
    /// <summary>
    /// 包加载异步操作：占用一个磁盘加载准入槽位，取回包体字节并创建本机包对象。
    /// 取字节走 <see cref="IBundlePayloadProvider"/>：本地来源第一次轮询就完成，
    /// WebGL 与小游戏平台则跨帧等待 URL 请求，加载器本身不需要区分两者。
    /// 引擎请求的优先级取自包加载器的有效优先级，绝不使用固定常量。
    /// </summary>
    public sealed class LoadBundleOperation : AsyncOperationBase
    {
        private readonly BundleCache m_Cache;
        private readonly BundleLoader m_Loader;
        private IEngineRequest m_BundleRequest;
        private object m_FetchHandle;
        private bool m_PayloadReady;

        public LoadBundleOperation(BundleCache cache, BundleLoader loader, int priority)
        {
            m_Cache = cache;
            m_Loader = loader;
            Priority = priority;

            // 存活期计数：完成、失败与取消都会触发完成回调，配对消减不会漏。
            loader?.AddInFlightLoad();
            AddCompletionCallback(_ => loader?.RemoveInFlightLoad());
        }

        internal void Cancel()
        {
            if (IsDone) return;
            if (m_FetchHandle != null)
            {
                object fetch = m_FetchHandle;
                m_FetchHandle = null;
                m_Cache.PayloadProvider.Abandon(fetch);
            }

            IEngineRequest request = m_BundleRequest;
            m_BundleRequest = null;
            if (request != null)
            {
                if (request.IsDone) m_Cache.Engine.UnloadBundle(request);
                else if (request.NativeOperation != null)
                    request.NativeOperation.completed += _ => m_Cache.Engine.UnloadBundle(request);
                else AsyncOperationSystem.Submit(new DrainEngineRequest(request, () => m_Cache.Engine.UnloadBundle(request)));
            }

            if (Status == EOperationStatus.NotStarted) Start();
            FailLoader("资源包已销毁");
        }

        protected override void OnStart()
        {
            if (m_Loader == null || m_Cache == null)
            {
                SetFailed("包加载器为空");
                return;
            }

            if (m_Loader.IsLoaded)
            {
                SetSucceeded();
                return;
            }

            if (m_Cache.IsDestroyed)
            {
                SetFailed("资源包已销毁");
                return;
            }

            if (m_Cache.SkipPayloadRead)
            {
                CreateBundle(null);
                return;
            }

            IBundlePayloadProvider provider = m_Cache.PayloadProvider;
            if (provider == null)
            {
                FailLoader("未配置包体字节来源");
                return;
            }

            m_FetchHandle = provider.BeginFetch(m_Loader.FileName);
            PollPayload();
        }

        protected override void OnUpdate()
        {
            if (IsDone)
            {
                return;
            }

            if (!m_PayloadReady)
            {
                PollPayload();
                return;
            }

            if (m_BundleRequest != null && m_BundleRequest.IsDone)
            {
                Finish();
            }
        }

        /// <summary>轮询一次字节供给；就绪后立刻创建包体，失败则把结论写回加载器。</summary>
        private void PollPayload()
        {
            IBundlePayloadProvider provider = m_Cache.PayloadProvider;
            if (provider == null || m_FetchHandle == null)
            {
                FailLoader("未配置包体字节来源");
                return;
            }

            EPayloadFetchStatus status = provider.TryTake(m_FetchHandle, out byte[] raw, out string error);
            if (status == EPayloadFetchStatus.Pending)
            {
                return;
            }

            object handle = m_FetchHandle;
            m_FetchHandle = null;

            if (status == EPayloadFetchStatus.Failed)
            {
                provider.Abandon(handle);
                FailLoader(string.IsNullOrEmpty(error) ? "包体读取失败: " + m_Loader.FileName : error);
                return;
            }

            if (!m_Cache.TryDecryptPayload(m_Loader.FileName, raw, out byte[] payload, out string decryptError))
            {
                FailLoader(decryptError);
                return;
            }

            m_Cache.MarkDiskRead();
            m_PayloadReady = true;
            CreateBundle(payload);
        }

        private void CreateBundle(byte[] payload)
        {
            m_Loader.ParseCount++;
            m_Loader.UnloadAt = double.PositiveInfinity;

            m_BundleRequest = m_Cache.Engine.CreateBundle(m_Loader.BundleName, payload, m_Loader.RefreshPriority());
            if (m_BundleRequest == null)
            {
                FailLoader("包创建请求创建失败: " + m_Loader.BundleName);
                return;
            }

            if (m_BundleRequest.IsDone)
            {
                Finish();
            }
        }

        private void FailLoader(string error)
        {
            m_Loader.IsFailed = true;
            m_Loader.Error = error;
            SetFailed(error);
        }

        private void Finish()
        {
            if (!m_BundleRequest.IsSucceeded)
            {
                FailLoader(string.IsNullOrEmpty(m_BundleRequest.Error) ? "包创建失败" : m_BundleRequest.Error);
                return;
            }

            if (m_Cache.IsDestroyed)
            {
                // 加载途中被销毁：不复活加载器，并立即释放刚创建的本机包体。
                m_Cache.Engine.UnloadBundle(m_BundleRequest);
                SetFailed("资源包已销毁");
                return;
            }

            m_Loader.BundleRequest = m_BundleRequest;
            m_Loader.IsLoaded = true;
            m_Loader.IsFailed = false;
            m_Loader.IsUnloaded = false;
            m_Loader.Error = string.Empty;
            SetSucceeded();
        }
    }
    // 自定义引擎可以没有 NativeOperation；仍必须在请求完成后释放结果。
    internal sealed class DrainEngineRequest : AsyncOperationBase
    {
        private readonly IEngineRequest m_Request;
        private readonly System.Action m_Release;
        internal DrainEngineRequest(IEngineRequest request, System.Action release)
        {
            m_Request = request;
            m_Release = release;
        }
        protected override void OnUpdate()
        {
            if (!m_Request.IsDone) return;
            m_Release();
            SetSucceeded();
        }
    }

}
