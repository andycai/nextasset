using NextAsset.AsyncOperation;

namespace NextAsset.Loading
{
    /// <summary>
    /// 包加载异步操作：占用一个磁盘加载准入槽位，读取包体字节并创建本机包对象。
    /// 引擎请求的优先级取自包加载器的有效优先级，绝不使用固定常量。
    /// </summary>
    public sealed class LoadBundleOperation : AsyncOperationBase
    {
        private readonly BundleCache m_Cache;
        private readonly BundleLoader m_Loader;
        private IEngineRequest m_BundleRequest;

        public LoadBundleOperation(BundleCache cache, BundleLoader loader, int priority)
        {
            m_Cache = cache;
            m_Loader = loader;
            Priority = priority;
        }

        public BundleLoader Loader => m_Loader;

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

            byte[] payload = null;
            if (!m_Cache.SkipPayloadRead)
            {
                if (!m_Cache.TryReadPayload(m_Loader.BundleName, out payload, out string error))
                {
                    m_Loader.IsFailed = true;
                    m_Loader.Error = error;
                    SetFailed(error);
                    return;
                }

                m_Cache.MarkDiskRead();
            }

            m_Loader.ParseCount++;
            m_Loader.Payload = payload;
            m_Loader.UnloadAt = double.PositiveInfinity;

            m_BundleRequest = m_Cache.Engine.CreateBundle(m_Loader.BundleName, payload, m_Loader.RefreshPriority());
            if (m_BundleRequest == null)
            {
                m_Loader.IsFailed = true;
                m_Loader.Error = "包创建请求创建失败: " + m_Loader.BundleName;
                SetFailed(m_Loader.Error);
                return;
            }

            if (m_BundleRequest.IsDone)
            {
                Finish();
            }
        }

        protected override void OnUpdate()
        {
            if (m_BundleRequest == null || IsDone)
            {
                return;
            }

            if (m_BundleRequest.IsDone)
            {
                Finish();
            }
        }

        private void Finish()
        {
            if (!m_BundleRequest.IsSucceeded)
            {
                m_Loader.IsFailed = true;
                m_Loader.Error = string.IsNullOrEmpty(m_BundleRequest.Error) ? "包创建失败" : m_BundleRequest.Error;
                SetFailed(m_Loader.Error);
                return;
            }

            m_Loader.IsLoaded = true;
            m_Loader.IsFailed = false;
            m_Loader.IsUnloaded = false;
            m_Loader.Error = string.Empty;
            SetSucceeded();
        }
    }
}
