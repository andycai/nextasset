using System;
using System.Collections.Generic;
using NextAsset.AsyncOperation;

namespace NextAsset.Download
{
    /// <summary>
    /// 下载调度器：持有待启动任务，按（车道、有效优先级、加入顺序）放行，执行总并发与每帧启动上限，
    /// 维护 VIP 硬预留槽位与只作用于普通车道的老化提升。
    /// </summary>
    public sealed class DownloadScheduler
    {
        private sealed class ScheduleItem
        {
            public DownloadTask Task;
            public long SubmitIndex;
            public double EnqueueTime;
            public int BasePriority;
            public int EffectivePriority;
            public ELane Lane;
            public bool Running;
        }

        private readonly List<ScheduleItem> m_Items = new List<ScheduleItem>();
        private readonly List<ScheduleItem> m_Pending = new List<ScheduleItem>();
        private readonly List<ScheduleItem> m_Running = new List<ScheduleItem>();
        private readonly Func<double> m_TimeProvider;
        private long m_NextSubmitIndex;
        private int m_RunningNormalCount;
        private int m_RunningVipCount;

        public DownloadScheduler(DownloadSettings settings, Func<double> timeProvider = null, DownloadStatistics statistics = null)
        {
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            Statistics = statistics ?? new DownloadStatistics();
            m_TimeProvider = timeProvider ?? DefaultTime;
        }

        public DownloadSettings Settings { get; }

        public DownloadStatistics Statistics { get; }

        public int RunningCount => m_Running.Count;

        public int PendingCount => m_Pending.Count;

        public int RunningNormalCount => m_RunningNormalCount;

        public int RunningVipCount => m_RunningVipCount;

        /// <summary>登记过的全部任务（含已完成），供业务观察。</summary>
        public IReadOnlyList<DownloadTask> Tasks
        {
            get
            {
                var tasks = new List<DownloadTask>(m_Items.Count);
                for (int i = 0; i < m_Items.Count; i++)
                {
                    tasks.Add(m_Items[i].Task);
                }

                return tasks;
            }
        }

        public void Submit(DownloadTask task)
        {
            if (task == null)
            {
                throw new ArgumentNullException(nameof(task));
            }

            for (int i = 0; i < m_Items.Count; i++)
            {
                if (ReferenceEquals(m_Items[i].Task, task))
                {
                    return; // 同一任务只登记一次。
                }
            }

            var item = new ScheduleItem
            {
                Task = task,
                SubmitIndex = m_NextSubmitIndex++,
                EnqueueTime = m_TimeProvider(),
            };
            m_Items.Add(item);
            m_Pending.Add(item);
            Statistics.Add(task);
        }

        public bool Cancel(DownloadTask task)
        {
            return task != null && task.Cancel();
        }

        public bool Pause(DownloadTask task)
        {
            if (task == null)
            {
                return false;
            }

            return task.Pause();
        }

        public bool Resume(DownloadTask task)
        {
            if (task == null || !task.Resume())
            {
                return false;
            }

            ScheduleItem item = GetItem(task);
            if (item != null && !item.Running && m_Pending.IndexOf(item) < 0)
            {
                m_Pending.Add(item);
            }

            return true;
        }

        public ELane GetLane(DownloadTask task)
        {
            ScheduleItem item = GetItem(task);
            return item != null ? item.Lane : LaneOf(task.EffectivePriority);
        }

        public int GetEffectivePriority(DownloadTask task)
        {
            ScheduleItem item = GetItem(task);
            if (item != null && !item.Running)
            {
                RefreshKey(item);
            }

            return item != null ? item.EffectivePriority : task.EffectivePriority;
        }

        /// <summary>一帧推进：重算待启动排序键、按槽位与每帧上限准入，再推进执行中任务并回收完成项。</summary>
        public void Tick()
        {
            RecycleTerminated();
            RequeuePaused();

            for (int i = 0; i < m_Pending.Count; i++)
            {
                RefreshKey(m_Pending[i]);
            }

            m_Pending.Sort(CompareItems);
            AdmitWaiting();
            StepRunning();
        }

        private void AdmitWaiting()
        {
            if (m_Pending.Count == 0)
            {
                return;
            }

            double now = m_TimeProvider();
            int startsThisFrame = 0;
            for (int i = 0; i < m_Pending.Count; i++)
            {
                if (startsThisFrame >= Settings.MaxStartsPerFrame)
                {
                    break;
                }

                ScheduleItem item = m_Pending[i];
                if (!item.Task.CanStart(now))
                {
                    continue;
                }

                bool canAdmit = item.Lane == ELane.Vip
                    ? m_Running.Count < Settings.TotalConcurrency
                    : m_RunningNormalCount < Settings.NormalConcurrency;
                if (!canAdmit)
                {
                    continue; // 预留槽空闲时也不借给普通任务；继续检查后续项以保证 VIP 不被普通项阻塞。
                }

                m_Pending.RemoveAt(i);
                i--;
                item.Running = true;
                m_Running.Add(item);
                if (item.Lane == ELane.Vip)
                {
                    m_RunningVipCount++;
                }
                else
                {
                    m_RunningNormalCount++;
                }

                startsThisFrame++;
                item.Task.StartTransfer();
            }
        }

        private void StepRunning()
        {
            for (int i = 0; i < m_Running.Count; i++)
            {
                m_Running[i].Task.Step();
            }

            RecycleTerminated();
        }

        /// <summary>
        /// 丢弃已终结任务的调度条目（它们既不在待启动也不在执行中）。
        /// 与 <see cref="DownloadTaskRegistry.ArchiveTerminal"/> 配对使用，避免历史条目拖慢每帧重算。
        /// </summary>
        public int PruneTerminal()
        {
            int pruned = 0;
            for (int i = m_Items.Count - 1; i >= 0; i--)
            {
                if (!m_Items[i].Task.IsTerminal)
                {
                    continue;
                }

                m_Items.RemoveAt(i);
                pruned++;
            }

            return pruned;
        }

        private void RecycleTerminated()
        {
            for (int i = m_Pending.Count - 1; i >= 0; i--)
            {
                if (m_Pending[i].Task.IsTerminal)
                {
                    m_Pending.RemoveAt(i);
                }
            }

            for (int i = m_Running.Count - 1; i >= 0; i--)
            {
                ScheduleItem item = m_Running[i];
                if (!item.Task.IsTerminal)
                {
                    continue;
                }

                ReleaseSlot(item);
                m_Running.RemoveAt(i);
            }
        }

        private void RequeuePaused()
        {
            for (int i = m_Running.Count - 1; i >= 0; i--)
            {
                ScheduleItem item = m_Running[i];
                if (item.Task.State != EDownloadTaskState.Paused && item.Task.State != EDownloadTaskState.Waiting)
                {
                    continue;
                }

                ReleaseSlot(item);
                m_Running.RemoveAt(i);
                m_Pending.Add(item);
            }
        }

        private void ReleaseSlot(ScheduleItem item)
        {
            if (item.Lane == ELane.Vip)
            {
                m_RunningVipCount--;
            }
            else
            {
                m_RunningNormalCount--;
            }

            item.Running = false;
        }

        private void RefreshKey(ScheduleItem item)
        {
            item.BasePriority = item.Task.EffectivePriority;
            item.Lane = LaneOf(item.BasePriority);
            if (item.Lane != ELane.Normal)
            {
                item.EffectivePriority = item.BasePriority;
                return;
            }

            double waited = m_TimeProvider() - item.EnqueueTime;
            long steps = waited > 0 ? (long)(waited / Settings.AgingIntervalSeconds) : 0;
            long boost = steps * Settings.AgingBoostPerStep;
            if (boost > Settings.AgingMaxBoost)
            {
                boost = Settings.AgingMaxBoost;
            }

            // 无论老化多久，普通任务的排序键都严格小于关键阈值，不会越入 VIP 车道。
            long effective = item.BasePriority + boost;
            long ceiling = NextAsset.Utility.NextAssetSettings.CriticalPriority - 1;
            item.EffectivePriority = (int)Math.Min(effective, ceiling);
        }

        private ScheduleItem GetItem(DownloadTask task)
        {
            if (task == null)
            {
                return null;
            }

            for (int i = 0; i < m_Items.Count; i++)
            {
                if (ReferenceEquals(m_Items[i].Task, task))
                {
                    return m_Items[i];
                }
            }

            return null;
        }

        private static ELane LaneOf(int basePriority)
        {
            return basePriority >= NextAsset.Utility.NextAssetSettings.CriticalPriority ? ELane.Vip : ELane.Normal;
        }

        private static int CompareItems(ScheduleItem a, ScheduleItem b)
        {
            if (a.Lane != b.Lane)
            {
                return a.Lane.CompareTo(b.Lane); // VIP 车道整体先于普通车道。
            }

            int byPriority = b.EffectivePriority.CompareTo(a.EffectivePriority);
            return byPriority != 0 ? byPriority : a.SubmitIndex.CompareTo(b.SubmitIndex);
        }

        private static double DefaultTime()
        {
            return UnityEngine.Time.realtimeSinceStartupAsDouble;
        }
    }
}
