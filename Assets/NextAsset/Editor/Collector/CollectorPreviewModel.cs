using System;
using System.Collections.Generic;

namespace NextAsset.Editor.Collector
{
    /// <summary>
    /// 收集预览的筛选与下钻状态：全部是纯数据运算，不碰 IMGUI。
    /// 抽屉逻辑放在窗口里就只能靠肉眼验收，放在这里才能被断言钉住。
    /// 关键词命中包名或包内任一资源路径；选中包后资源列表按同一关键词再筛一次。
    /// </summary>
    public sealed class CollectorPreviewModel
    {
        private readonly List<int> m_VisibleBundles = new List<int>();
        private readonly List<string> m_VisibleAssets = new List<string>();
        private CollectResult m_Result;

        /// <summary>当前可见包的原始下标（对应 <see cref="CollectResult.Bundles"/>）。</summary>
        public IReadOnlyList<int> VisibleBundles => m_VisibleBundles;

        /// <summary>当前选中包内的可见资源路径。</summary>
        public IReadOnlyList<string> VisibleAssets => m_VisibleAssets;

        /// <summary>筛选关键词；空串表示不过滤。</summary>
        public string Filter { get; private set; } = string.Empty;

        /// <summary>选中包在 <see cref="VisibleBundles"/> 里的下标。</summary>
        public int VisibleBundleIndex { get; private set; }

        /// <summary>选中包的原始下标；没有选中时为 -1。</summary>
        public int BundleIndex => m_VisibleBundles.Count == 0
            ? -1
            : m_VisibleBundles[Math.Min(Math.Max(VisibleBundleIndex, 0), m_VisibleBundles.Count - 1)];

        /// <summary>当前选中的包；没有匹配包时为 null。</summary>
        public CollectedBundle SelectedBundle
        {
            get
            {
                int index = BundleIndex;
                return m_Result == null || index < 0 || index >= m_Result.Bundles.Count
                    ? null
                    : m_Result.Bundles[index];
            }
        }

        /// <summary>绑定一份收集结果并重置筛选与选择；传 null 等同清空。</summary>
        public void Bind(CollectResult result)
        {
            m_Result = result;
            Filter = string.Empty;
            VisibleBundleIndex = 0;
            Rebuild();
        }

        /// <summary>设置关键词并重建两个列表。关键词不变时是 no-op，避免每帧重算。</summary>
        public void SetFilter(string filter)
        {
            string normalized = filter ?? string.Empty;
            if (string.Equals(normalized, Filter, StringComparison.Ordinal))
            {
                return;
            }

            Filter = normalized;
            VisibleBundleIndex = 0;
            Rebuild();
        }

        /// <summary>选中第 index 个可见包；越界时忽略。</summary>
        public void SelectVisibleBundle(int index)
        {
            if (index < 0 || index >= m_VisibleBundles.Count || index == VisibleBundleIndex)
            {
                return;
            }

            VisibleBundleIndex = index;
            RebuildAssets();
        }

        /// <summary>按关键词匹配单个包：包名或任一资源路径包含关键词即命中。</summary>
        public static bool MatchesBundle(CollectedBundle bundle, string keyword)
        {
            if (bundle == null)
            {
                return false;
            }

            if (string.IsNullOrEmpty(keyword))
            {
                return true;
            }

            if (bundle.BundleName != null
                && bundle.BundleName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            for (int i = 0; i < bundle.AssetPaths.Count; i++)
            {
                if (bundle.AssetPaths[i] != null
                    && bundle.AssetPaths[i].IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private void Rebuild()
        {
            m_VisibleBundles.Clear();
            m_VisibleAssets.Clear();
            if (m_Result == null)
            {
                return;
            }

            string keyword = Filter.Trim();
            for (int i = 0; i < m_Result.Bundles.Count; i++)
            {
                if (MatchesBundle(m_Result.Bundles[i], keyword))
                {
                    m_VisibleBundles.Add(i);
                }
            }

            RebuildAssets();
        }

        private void RebuildAssets()
        {
            m_VisibleAssets.Clear();
            CollectedBundle bundle = SelectedBundle;
            if (bundle == null)
            {
                return;
            }

            string keyword = Filter.Trim();
            for (int i = 0; i < bundle.AssetPaths.Count; i++)
            {
                string path = bundle.AssetPaths[i];
                if (keyword.Length == 0
                    || (path != null && path.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    m_VisibleAssets.Add(path);
                }
            }
        }
    }
}
