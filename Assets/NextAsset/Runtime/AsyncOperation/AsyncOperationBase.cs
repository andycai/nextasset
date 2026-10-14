using System;
using System.Collections;
using System.Collections.Generic;

namespace NextAsset.AsyncOperation
{
    /// <summary>
    /// 异步操作基类：统一承载状态、进度、错误、优先级、子操作组合与完成通知。
    /// 可被语言级 await、协程 yield 与同步等待三种方式消费。
    /// </summary>
    public abstract class AsyncOperationBase : IEnumerator
    {
        private readonly List<AsyncOperationBase> m_Children = new List<AsyncOperationBase>();
        private readonly List<Action<AsyncOperationBase>> m_Callbacks = new List<Action<AsyncOperationBase>>();
        private EOperationStatus m_Status;
        private string m_Error = string.Empty;
        private float m_Progress;

        /// <summary>当前状态；进入成功或失败后不可逆。</summary>
        public EOperationStatus Status => m_Status;

        public bool IsDone => m_Status == EOperationStatus.Succeeded || m_Status == EOperationStatus.Failed;

        public bool IsSucceeded => m_Status == EOperationStatus.Succeeded;

        public bool IsFailed => m_Status == EOperationStatus.Failed;

        /// <summary>错误描述；成功时为空字符串。</summary>
        public string Error => m_Error;

        /// <summary>进度 0 到 1；未开始为 0，带子操作时为子操作平均进度。</summary>
        public float Progress
        {
            get
            {
                if (m_Children.Count == 0)
                {
                    return m_Progress;
                }

                float sum = 0f;
                for (int i = 0; i < m_Children.Count; i++)
                {
                    sum += m_Children[i].Progress;
                }

                return sum / m_Children.Count;
            }
        }

        /// <summary>基础优先级：数值越大越优先，允许负值（后台 -100、常规 0..100、关键 1000）。</summary>
        public int Priority { get; set; }

        public OperationAwaiter GetAwaiter()
        {
            return new OperationAwaiter(this);
        }

        /// <summary>同步等待：在主循环外反复推进本操作直至完成；失败返回 false，不抛异常。</summary>
        public bool WaitForCompletion()
        {
            if (m_Status == EOperationStatus.NotStarted)
            {
                Start();
            }

            while (!IsDone)
            {
                Step();
            }

            return m_Status == EOperationStatus.Succeeded;
        }

        /// <summary>订阅完成通知：完成时同步触发一次；对已完成操作订阅立即触发一次。</summary>
        public void AddCompletionCallback(Action<AsyncOperationBase> callback)
        {
            if (callback == null)
            {
                throw new ArgumentNullException(nameof(callback));
            }

            m_Callbacks.Add(callback);
            if (IsDone)
            {
                callback(this);
            }
        }

        public void RemoveCompletionCallback(Action<AsyncOperationBase> callback)
        {
            m_Callbacks.Remove(callback);
        }

        /// <summary>添加子操作：父操作在全部子操作完成前不得完成；任一子操作失败即失败。</summary>
        public void AddChild(AsyncOperationBase child)
        {
            if (child == null)
            {
                throw new ArgumentNullException(nameof(child));
            }

            m_Children.Add(child);
            if (m_Status == EOperationStatus.Running)
            {
                child.Start();
            }
        }

        /// <summary>设置自身进度（0 到 1，越界取边界）；带子操作时只读属性返回子操作平均进度。</summary>
        protected void SetProgress(float value)
        {
            if (value < 0f)
            {
                value = 0f;
            }
            else if (value > 1f)
            {
                value = 1f;
            }

            m_Progress = value;
        }

        /// <summary>置成功：仅在运行中且全部子操作完成时生效，其余情况被忽略。</summary>
        protected void SetSucceeded()
        {
            if (m_Status != EOperationStatus.Running || !AllChildrenDone())
            {
                return;
            }

            m_Status = EOperationStatus.Succeeded;
            m_Error = string.Empty;
            FireCompleted();
        }

        /// <summary>置失败：仅在运行中时生效，携带错误描述，其余情况被忽略。</summary>
        protected void SetFailed(string error)
        {
            if (m_Status != EOperationStatus.Running)
            {
                return;
            }

            m_Status = EOperationStatus.Failed;
            m_Error = error ?? string.Empty;
            FireCompleted();
        }

        /// <summary>开始时回调（子操作已先行启动）。</summary>
        protected virtual void OnStart()
        {
        }

        /// <summary>每步推进回调；子类在此推进工作并调用置成功/置失败。</summary>
        protected virtual void OnUpdate()
        {
        }

        internal void Start()
        {
            if (m_Status != EOperationStatus.NotStarted)
            {
                return;
            }

            m_Status = EOperationStatus.Running;
            for (int i = 0; i < m_Children.Count; i++)
            {
                m_Children[i].Start();
            }

            OnStart();
        }

        internal void Step()
        {
            if (m_Status != EOperationStatus.Running)
            {
                return;
            }

            OnUpdate();
            if (m_Status != EOperationStatus.Running)
            {
                return;
            }

            for (int i = 0; i < m_Children.Count; i++)
            {
                var child = m_Children[i];
                child.Step();
                if (child.IsFailed)
                {
                    SetFailed(child.Error);
                    return;
                }
            }

            if (m_Children.Count > 0 && AllChildrenDone())
            {
                SetSucceeded(); // 组合操作：全部子操作成功后自动完成；简单操作只由 OnUpdate 显式完成。
            }
        }

        internal void AddContinuation(Action continuation)
        {
            AddCompletionCallback(_ => continuation());
        }

        private bool AllChildrenDone()
        {
            for (int i = 0; i < m_Children.Count; i++)
            {
                if (!m_Children[i].IsDone)
                {
                    return false;
                }
            }

            return true;
        }

        private void FireCompleted()
        {
            // 快照遍历：通知过程中新增的订阅走 AddCompletionCallback 的立即触发路径，不会重复。
            var snapshot = m_Callbacks.ToArray();
            for (int i = 0; i < snapshot.Length; i++)
            {
                snapshot[i](this);
            }
        }

        // 协程等待：yield 本对象时 Unity 每帧轮询 MoveNext；未完成返回 true。
        bool IEnumerator.MoveNext()
        {
            return !IsDone;
        }

        object IEnumerator.Current
        {
            get { return null; }
        }

        void IEnumerator.Reset()
        {
            throw new NotSupportedException("异步操作不支持 Reset");
        }
    }
}
