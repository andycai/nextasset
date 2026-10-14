using NextAsset.AsyncOperation;

namespace NextAsset.Loading
{
    /// <summary>
    /// 句柄基类：统一承载状态、进度、错误、有效性与幂等释放。
    /// 加载成功且未释放时有效；失败句柄携带非空错误描述且读取结果为空。
    /// </summary>
    public abstract class HandleBase
    {
        private bool m_Released;

        protected HandleBase(string address, int priority)
        {
            Address = address ?? string.Empty;
            Priority = priority;
        }

        public string Address { get; }

        /// <summary>调用方指定的优先级。</summary>
        public int Priority { get; }

        public EOperationStatus Status { get; internal set; } = EOperationStatus.Running;

        public string Error { get; internal set; } = string.Empty;

        public float Progress { get; internal set; }

        public bool IsDone => Status == EOperationStatus.Succeeded || Status == EOperationStatus.Failed;

        public bool IsSucceeded => Status == EOperationStatus.Succeeded;

        public bool IsFailed => Status == EOperationStatus.Failed;

        public bool IsReleased => m_Released;

        /// <summary>句柄有效：加载成功且未释放。</summary>
        public bool IsValid => !m_Released && Status == EOperationStatus.Succeeded;

        internal ProviderBase Provider { get; set; }

        /// <summary>释放句柄：幂等；重复释放不抛异常，也不会再次减少引用计数。</summary>
        public void Release()
        {
            if (m_Released)
            {
                return;
            }

            m_Released = true;
            ProviderBase provider = Provider;
            Provider = null;
            provider?.ReleaseHandle(this);
        }

        internal void MarkSucceeded()
        {
            if (IsDone)
            {
                return;
            }

            Status = EOperationStatus.Succeeded;
            Error = string.Empty;
            Progress = 1f;
        }

        internal void MarkFailed(string error)
        {
            if (IsDone)
            {
                return;
            }

            Status = EOperationStatus.Failed;
            Error = string.IsNullOrEmpty(error) ? "加载失败" : error;
        }

        internal void Invalidate(string error)
        {
            m_Released = true;
            Provider = null;
            MarkFailed(error);
        }
    }
}
