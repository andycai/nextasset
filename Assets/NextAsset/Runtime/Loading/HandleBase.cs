using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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
        private List<Action> m_Continuations;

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

        /// <summary>
        /// 语言级等待器：使 <c>await handle</c> 可用。
        /// 句柄的完成由包级 Tick 推进，所以续体必须挂在「句柄完成」这一刻上，而不是靠轮询。
        /// </summary>
        public HandleAwaiter GetAwaiter()
        {
            return new HandleAwaiter(this);
        }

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
            MarkFailed("句柄已释放");
        }

        /// <summary>由提供者每帧写入引擎请求进度；越界取边界，已完成句柄不再接受写入。</summary>
        internal void SetProgress(float value)
        {
            if (IsDone)
            {
                return;
            }

            Progress = value < 0f ? 0f : (value > 1f ? 1f : value);
        }

        /// <summary>
        /// 登记完成续体：已完成时立即调用。句柄的完成可能发生在任何一次 Tick 里，
        /// 因此宿主不需要轮询，<c>await handle</c> 也能在完成那一刻被唤醒。
        /// </summary>
        internal void AddContinuation(Action continuation)
        {
            if (continuation == null)
            {
                return;
            }

            if (IsDone)
            {
                InvokeContinuation(continuation);
                return;
            }

            if (m_Continuations == null)
            {
                m_Continuations = new List<Action>();
            }

            m_Continuations.Add(continuation);
        }

        /// <summary>
        /// 唤醒全部等待者。快照遍历：续体里可能再订阅或释放句柄。
        /// 只在完成那一刻执行，不在帧路径上，因此这里的数组分配是可接受的。
        /// </summary>
        private void FireCompleted()
        {
            List<Action> continuations = m_Continuations;
            if (continuations == null)
            {
                return;
            }

            m_Continuations = null;
            Action[] snapshot = continuations.ToArray();
            for (int i = 0; i < snapshot.Length; i++)
            {
                InvokeContinuation(snapshot[i]);
            }
        }

        private static void InvokeContinuation(Action continuation)
        {
            try
            {
                continuation();
            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogException(exception);
            }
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
            FireCompleted();
        }

        internal void MarkFailed(string error)
        {
            if (IsDone)
            {
                return;
            }

            Status = EOperationStatus.Failed;
            Error = string.IsNullOrEmpty(error) ? "加载失败" : error;
            FireCompleted();
        }

        internal void Invalidate(string error)
        {
            m_Released = true;
            Provider = null;
            MarkFailed(error);
        }
    }

/// <summary>
    /// 句柄等待器：把「句柄完成」桥接为 await 续体调用。
    /// <para>
    /// 句柄的完成由包级 Tick 推进（提供者消费引擎请求后回写状态），没有后台线程会来唤醒它；
    /// 因此续体必须登记到句柄上，由 <see cref="HandleBase"/> 在置成功或置失败的那一刻统一唤醒。
    /// </para>
    /// <para>
    /// 与 <see cref="NextAsset.AsyncOperation.OperationAwaiter"/> 的区别：那个等的是异步操作，
    /// 这个等的是加载句柄；两者都不能互相替代（句柄不继承操作基类）。
    /// </para>
    /// </summary>
    public readonly struct HandleAwaiter : INotifyCompletion
    {
        private readonly HandleBase m_Handle;

        internal HandleAwaiter(HandleBase handle)
        {
            m_Handle = handle;
        }

        /// <summary>句柄已完成（成功或失败）时为真；失败也算完成，否则 await 会永久挂起。</summary>
        public bool IsCompleted => m_Handle == null || m_Handle.IsDone;

        /// <summary>等待完成后返回被等待的句柄本身，供检查 <c>IsSucceeded</c>、<c>Error</c> 与读结果。</summary>
        public HandleBase GetResult()
        {
            return m_Handle;
        }

        public void OnCompleted(Action continuation)
        {
            if (continuation == null)
            {
                throw new ArgumentNullException(nameof(continuation));
            }

            if (m_Handle == null)
            {
                continuation();
                return;
            }

            m_Handle.AddContinuation(continuation);
        }
    }
}
