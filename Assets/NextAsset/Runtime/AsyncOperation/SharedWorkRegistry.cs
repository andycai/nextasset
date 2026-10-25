using System;
using System.Collections.Generic;

namespace NextAsset.AsyncOperation
{
    /// <summary>
    /// 共享工作登记表：以工作标识为键维护请求者集合与依赖方集合。
    /// 基础优先级取全部请求者的最大值，再与全部依赖方（递归）的最大值合并；请求者归零且无依赖方时移除登记。
    /// <para>
    /// 本表运行在帧推进路径上（每次准入都会查询），因此依赖图查询**不得抛异常**：
    /// 一个坏掉的依赖边只能降级为「忽略这条边」，不能让整帧崩掉。
    /// 依赖成环在这里既不合法也无意义，遇到即跳过该边并记录，而不是让调用方去处理异常。
    /// </para>
    /// </summary>
    public sealed class SharedWorkRegistry
    {
        private readonly Dictionary<string, WorkEntry> m_Entries = new Dictionary<string, WorkEntry>();

        public void RegisterRequester(string workKey, object requester, int priority)
        {
            RequireWorkKey(workKey);
            if (requester == null)
            {
                throw new ArgumentNullException(nameof(requester));
            }

            Entry(workKey).Requesters[requester] = priority;
        }

        /// <summary>释放请求者；幂等：未登记的请求者不做任何事，不抛异常（生命周期回调可能在帧推进中被调用）。</summary>
        public void ReleaseRequester(string workKey, object requester)
        {
            if (requester == null || !m_Entries.TryGetValue(workKey ?? string.Empty, out WorkEntry entry))
            {
                return;
            }

            if (entry.Requesters.Remove(requester))
            {
                RemoveIfEmpty(workKey, entry);
            }
        }

        public void SetRequesterPriority(string workKey, object requester, int priority)
        {
            var entry = RequireEntry(workKey);
            if (requester == null || !entry.Requesters.ContainsKey(requester))
            {
                throw new ArgumentException($"请求者未登记于工作 {workKey}", nameof(requester));
            }

            entry.Requesters[requester] = priority;
        }

        /// <summary>最近一次被跳过的非法依赖（自依赖或成环）；排障用，为空表示没有。</summary>
        public string LastSkippedDependency { get; private set; } = string.Empty;

        /// <summary>
        /// 建立依赖：dependentKey 依赖 dependsOnKey；被依赖项的基础优先级不低于任何依赖方。
        /// 自依赖与成环的边被跳过（不抛异常）：这个方法会在加载路径上被调用，抛异常等于炸帧。
        /// </summary>
        /// <returns>边是否被接受。</returns>
        public bool AddDependency(string dependentKey, string dependsOnKey)
        {
            RequireWorkKey(dependentKey);
            RequireWorkKey(dependsOnKey);
            if (string.Equals(dependentKey, dependsOnKey, StringComparison.Ordinal))
            {
                LastSkippedDependency = "工作依赖自身: " + dependentKey;
                return false;
            }

            if (WouldCycle(dependentKey, dependsOnKey))
            {
                LastSkippedDependency = "依赖成环: " + dependentKey + " -> " + dependsOnKey;
                return false;
            }

            LastSkippedDependency = string.Empty;
            Entry(dependsOnKey).Dependents.Add(dependentKey);
            return true;
        }

        /// <summary>
        /// 加入这条边后是否成环。边语义是「dependentKey 依赖 dependsOnKey」，记录为
        /// Entry(dependsOnKey).Dependents += dependentKey，即依赖边指向「谁依赖我」。
        /// 因此从 dependentKey 出发沿 Dependents 走，若能走回 dependsOnKey，就说明 dependsOnKey
        /// 本来就（间接）依赖 dependentKey，再加这条边会成环。
        /// </summary>
        private bool WouldCycle(string dependentKey, string dependsOnKey)
        {
            if (!m_Entries.TryGetValue(dependentKey, out WorkEntry start))
            {
                return false;
            }

            var stack = new Stack<string>();
            var visited = new HashSet<string>(StringComparer.Ordinal);
            stack.Push(dependentKey);
            while (stack.Count > 0)
            {
                string current = stack.Pop();
                if (!visited.Add(current))
                {
                    continue;
                }

                if (string.Equals(current, dependsOnKey, StringComparison.Ordinal))
                {
                    return true;
                }

                if (!m_Entries.TryGetValue(current, out WorkEntry entry))
                {
                    continue;
                }

                foreach (string next in entry.Dependents)
                {
                    stack.Push(next);
                }
            }

            return false;
        }

        /// <summary>解析工作当前基础优先级（请求者与依赖方传播的最大值）；未登记或无贡献时返回 false。</summary>
        public bool TryGetBasePriority(string workKey, out int priority)
        {
            if (workKey != null && m_Entries.TryGetValue(workKey, out var entry))
            {
                return ResolveBasePriority(workKey, entry, new HashSet<string>(), out priority);
            }

            priority = 0;
            return false;
        }

        private bool ResolveBasePriority(string workKey, WorkEntry entry, HashSet<string> visited, out int priority)
        {
            if (!visited.Add(workKey))
            {
                // 防御性分支：AddDependency 已拒绝成环，这里再遇到只可能是外部构造的脏数据。
                // 帧推进路径上不抛异常，退回「这条边没有贡献」。
                priority = 0;
                return false;
            }

            bool hasValue = false;
            int max = 0;
            foreach (int value in entry.Requesters.Values)
            {
                if (!hasValue || value > max)
                {
                    max = value;
                    hasValue = true;
                }
            }

            foreach (string dependent in entry.Dependents)
            {
                if (m_Entries.TryGetValue(dependent, out var dependentEntry)
                    && ResolveBasePriority(dependent, dependentEntry, visited, out int dependentPriority))
                {
                    if (!hasValue || dependentPriority > max)
                    {
                        max = dependentPriority;
                        hasValue = true;
                    }
                }
            }

            // 回退访问标记：同一依赖方经菱形路径多次到达不视为成环，只有真环才抛出。
            visited.Remove(workKey);
            priority = max;
            return hasValue;
        }

        private static void RequireWorkKey(string workKey)
        {
            if (string.IsNullOrEmpty(workKey))
            {
                throw new ArgumentException("工作标识不能为空", nameof(workKey));
            }
        }

        private WorkEntry RequireEntry(string workKey)
        {
            RequireWorkKey(workKey);
            if (!m_Entries.TryGetValue(workKey, out var entry))
            {
                throw new ArgumentException($"工作未登记: {workKey}", nameof(workKey));
            }

            return entry;
        }

        private WorkEntry Entry(string workKey)
        {
            if (!m_Entries.TryGetValue(workKey, out var entry))
            {
                entry = new WorkEntry();
                m_Entries[workKey] = entry;
            }

            return entry;
        }

        private void RemoveIfEmpty(string workKey, WorkEntry entry)
        {
            if (entry.Requesters.Count == 0 && entry.Dependents.Count == 0)
            {
                m_Entries.Remove(workKey);
            }
        }

        private sealed class WorkEntry
        {
            public readonly Dictionary<object, int> Requesters = new Dictionary<object, int>();
            public readonly HashSet<string> Dependents = new HashSet<string>();
        }
    }
}
