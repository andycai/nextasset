using System;
using System.Collections.Generic;
using NextAsset.Utility;
using UnityEngine;

namespace NextAsset.AsyncOperation
{
    /// <summary>调度车道：VIP（关键优先级）车道持有硬预留槽位，先于普通车道取出。</summary>
    public enum ELane
    {
        Vip = 0,
        Normal = 1,
    }

    /// <summary>
    /// 优先级调度器：排序键为（车道、车道内有效优先级、提交序号）三元组。
    /// 有效优先级 = 基础优先级（含请求者/依赖传播的最大值）+ 老化提升（仅普通车道，且钳制在关键阈值之下）。
    /// </summary>
    public sealed class PriorityScheduler
    {
        private readonly NextAssetSettings m_Settings;
        private readonly Func<double> m_TimeProvider;
        private readonly List<ScheduleItem> m_Pending = new List<ScheduleItem>();
        private readonly List<ScheduleItem> m_Running = new List<ScheduleItem>();
        private long m_NextSubmitIndex;

        public PriorityScheduler(NextAssetSettings settings, Func<double> timeProvider = null)
        {
            m_Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            m_TimeProvider = timeProvider ?? DefaultTime;
        }

        /// <summary>共享工作登记表：请求者最大值与依赖继承参与基础优先级计算。</summary>
        public SharedWorkRegistry Registry { get; set; }

        public int PendingCount => m_Pending.Count;

        public int RunningCount => m_Running.Count;

        public int RunningNormalCount { get; private set; }

        public int RunningVipCount { get; private set; }

        public void Submit(AsyncOperationBase operation, string workKey = null)
        {
            if (operation == null)
            {
                throw new ArgumentNullException(nameof(operation));
            }

            m_Pending.Add(new ScheduleItem
            {
                Operation = operation,
                WorkKey = workKey,
                SubmitIndex = m_NextSubmitIndex++,
                EnqueueTime = m_TimeProvider(),
            });
        }

        /// <summary>一帧推进：先按排序键准入，再推进全部执行中操作并回收完成项。</summary>
        public void Tick()
        {
            AdmitWaiting();
            StepRunning();
        }

        /// <summary>查询操作所属车道：排队项按当前排序键判定，执行项按准入时车道，其余按基础优先级。</summary>
        public ELane GetLane(AsyncOperationBase operation)
        {
            for (int i = 0; i < m_Running.Count; i++)
            {
                if (ReferenceEquals(m_Running[i].Operation, operation))
                {
                    return m_Running[i].Lane;
                }
            }

            for (int i = 0; i < m_Pending.Count; i++)
            {
                if (ReferenceEquals(m_Pending[i].Operation, operation))
                {
                    RefreshSortKey(m_Pending[i]);
                    return m_Pending[i].Lane;
                }
            }

            return LaneOf(operation.Priority);
        }

        private void AdmitWaiting()
        {
            if (m_Pending.Count == 0)
            {
                return;
            }

            // 每轮准入前重算排序键：提交、优先级变更、请求者变化、依赖建立与老化都反映在最新键上。
            for (int i = 0; i < m_Pending.Count; i++)
            {
                RefreshSortKey(m_Pending[i]);
            }

            m_Pending.Sort(CompareItems);

            int normalCapacity = m_Settings.TotalSlots - m_Settings.VipReservedSlots;
            while (m_Pending.Count > 0)
            {
                var item = m_Pending[0];
                // VIP 只受总槽位约束（预留槽为其保底）；普通车道硬上限 = 总槽位 - VIP 预留，空闲预留不外借。
                bool canAdmit = item.Lane == ELane.Vip
                    ? m_Running.Count < m_Settings.TotalSlots
                    : RunningNormalCount < normalCapacity;
                if (!canAdmit)
                {
                    break;
                }

                m_Pending.RemoveAt(0);
                m_Running.Add(item);
                if (item.Lane == ELane.Vip)
                {
                    RunningVipCount++;
                }
                else
                {
                    RunningNormalCount++;
                }

                item.Operation.Start();
            }
        }

        private void StepRunning()
        {
            for (int i = 0; i < m_Running.Count; i++)
            {
                m_Running[i].Operation.Step();
            }

            RemoveCompleted();
        }

        internal void RemoveCompleted()
        {
            m_Pending.RemoveAll(item => item.Operation.IsDone);
            for (int i = m_Running.Count - 1; i >= 0; i--)
            {
                if (!m_Running[i].Operation.IsDone)
                {
                    continue;
                }

                if (m_Running[i].Lane == ELane.Vip)
                {
                    RunningVipCount--;
                }
                else
                {
                    RunningNormalCount--;
                }

                m_Running.RemoveAt(i);
            }
        }

        private void RefreshSortKey(ScheduleItem item)
        {
            item.BasePriority = ResolveBasePriority(item.Operation, item.WorkKey);
            item.Lane = LaneOf(item.BasePriority);
            if (item.Lane != ELane.Normal)
            {
                item.EffectivePriority = item.BasePriority;
                return;
            }

            double waited = m_TimeProvider() - item.EnqueueTime;
            long steps = waited > 0 ? (long)(waited / m_Settings.AgingIntervalSeconds) : 0;
            long boost = steps * m_Settings.AgingBoostPerStep;
            if (boost > m_Settings.AgingMaxBoost)
            {
                boost = m_Settings.AgingMaxBoost;
            }

            // 钳制在关键阈值之下：无论老化多久，普通项都不会越过 VIP 车道边界。
            long effective = Math.Min(item.BasePriority + boost, NextAssetSettings.CriticalPriority - 1);
            item.EffectivePriority = (int)effective;
        }

        private int ResolveBasePriority(AsyncOperationBase operation, string workKey)
        {
            int priority = operation.Priority;
            if (workKey != null && Registry != null && Registry.TryGetBasePriority(workKey, out int propagated))
            {
                priority = Math.Max(priority, propagated);
            }

            return priority;
        }

        private static ELane LaneOf(int basePriority)
        {
            return basePriority >= NextAssetSettings.CriticalPriority ? ELane.Vip : ELane.Normal;
        }

        private static int CompareItems(ScheduleItem a, ScheduleItem b)
        {
            if (a.Lane != b.Lane)
            {
                return a.Lane.CompareTo(b.Lane); // VIP 车道整体在普通车道之前。
            }

            int byPriority = b.EffectivePriority.CompareTo(a.EffectivePriority); // 车道内有效优先级降序。
            if (byPriority != 0)
            {
                return byPriority;
            }

            return a.SubmitIndex.CompareTo(b.SubmitIndex); // 同优先级按提交顺序。
        }

        private static double DefaultTime()
        {
            return Time.realtimeSinceStartupAsDouble;
        }

        private sealed class ScheduleItem
        {
            public AsyncOperationBase Operation;
            public string WorkKey;
            public long SubmitIndex;
            public double EnqueueTime;
            public int BasePriority;
            public ELane Lane;
            public int EffectivePriority;
        }
    }
}
