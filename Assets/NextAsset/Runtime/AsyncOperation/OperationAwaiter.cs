using System;
using System.Runtime.CompilerServices;

namespace NextAsset.AsyncOperation
{
    /// <summary>语言级等待器：把操作完成通知桥接为 await 续体调用。</summary>
    public readonly struct OperationAwaiter : INotifyCompletion
    {
        private readonly AsyncOperationBase m_Operation;

        internal OperationAwaiter(AsyncOperationBase operation)
        {
            m_Operation = operation;
        }

        public bool IsCompleted
        {
            get { return m_Operation.IsDone; }
        }

        /// <summary>等待完成后返回被等待的操作本身，供检查状态与结果。</summary>
        public AsyncOperationBase GetResult()
        {
            return m_Operation;
        }

        public void OnCompleted(Action continuation)
        {
            if (continuation == null)
            {
                throw new ArgumentNullException(nameof(continuation));
            }

            m_Operation.AddContinuation(continuation);
        }
    }
}
