using System;
using System.Collections.Generic;

namespace NextAsset.Editor
{
    /// <summary>
    /// 编辑器列表的过滤结果缓存：只在「数据源实例 / 过滤条件 / 行数」变化时重算。
    /// <para>
    /// IMGUI 的 OnGUI 每次鼠标移动、按键、重绘都会跑一遍，把过滤写在 Draw 里就是每帧 O(n)：
    /// 5 万条资源的报告每帧做 5 万次字符串比较，而其中 99% 的帧输入根本没变。
    /// 虚拟列表只省了「画」，省不掉这次遍历——这里补的正是那一步。
    /// </para>
    /// <para>
    /// 三个要素都参与判新：换报告（实例变）、改关键词（条件变）、
    /// 运行时包体增减（行数变）都会触发重算，不会读到上一次的残留结果。
    /// </para>
    /// </summary>
    public sealed class EditorRowFilter
    {
        private readonly List<int> m_Rows = new List<int>();
        private object m_Source;
        private string m_AppliedKey;
        private int m_AppliedCount = -1;

        /// <summary>
        /// 列表过滤的统一判定：空关键词命中一切，否则大小写不敏感的子串匹配；value 为 null 时只在空关键词下命中。
        /// 报告窗口、收集预览、包体列表都用这一条，避免同一语义在三处各写一遍。
        /// 这里**不做 Trim**：调用方决定空白关键词算「无过滤」还是「按空格匹配」，两种语义目前都存在。
        /// </summary>
        public static bool Matches(string keyword, string value)
        {
            return string.IsNullOrEmpty(keyword)
                || (value != null && value.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>当前命中行的下标列表（对应调用方数据源里的位置）。</summary>
        public IReadOnlyList<int> Rows => m_Rows;

        /// <summary>实际重算过多少次；只用于断言「没变化时不该重算」。</summary>
        public int RecomputeCount { get; private set; }

        /// <summary>丢弃缓存，强制下次重算。</summary>
        public void Invalidate()
        {
            m_Source = null;
            m_AppliedKey = null;
            m_AppliedCount = -1;
        }

        /// <summary>
        /// 确保过滤结果是最新的。source 用引用相等判新，filterKey 用字符串相等，
        /// count 是数据源当前行数；matches 对每一行返回是否命中。
        /// </summary>
        public void Ensure(object source, string filterKey, int count, Func<int, bool> matches)
        {
            string key = filterKey ?? string.Empty;
            if (ReferenceEquals(source, m_Source)
                && string.Equals(key, m_AppliedKey, StringComparison.Ordinal)
                && count == m_AppliedCount)
            {
                return;
            }

            m_Source = source;
            m_AppliedKey = key;
            m_AppliedCount = count;
            RecomputeCount++;

            m_Rows.Clear();
            if (source == null || matches == null || count <= 0)
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                if (matches(i))
                {
                    m_Rows.Add(i);
                }
            }
        }
    }
}
