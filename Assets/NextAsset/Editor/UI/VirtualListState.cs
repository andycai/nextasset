using System;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor
{
    /// <summary>
    /// IMGUI 虚拟列表：只绘制可视区内的行，滚动位置跨帧保存。
    /// 取代「只显示前 N 行」的硬截断——行数再多也能滚到，每帧开销只与可视行数有关。
    /// 用法：<c>state.Draw(total, (index, row) => { GUI.Label(row, ...); })</c>。
    /// </summary>
    internal sealed class VirtualListState
    {
        private Vector2 m_Scroll;

        public VirtualListState(float height, float rowHeight = 18f)
        {
            Height = height;
            RowHeight = rowHeight;
        }

        /// <summary>列表高度（像素）。</summary>
        public float Height { get; set; }

        /// <summary>行高（像素）。</summary>
        public float RowHeight { get; set; }

        /// <summary>滚动回顶部：筛选条件变化后调用，避免停在上一次的位置。</summary>
        public void ResetScroll()
        {
            m_Scroll = Vector2.zero;
        }

        /// <summary>绘制 total 行；drawRow 只对可视区（含上下各一行缓冲）内的行调用。</summary>
        public void Draw(int total, Action<int, Rect> drawRow)
        {
            if (drawRow == null)
            {
                return;
            }

            Rect view = GUILayoutUtility.GetRect(0f, Height, GUILayout.ExpandWidth(true));
            float contentHeight = Mathf.Max(total * RowHeight, view.height);
            Rect content = new Rect(0f, 0f, Mathf.Max(0f, view.width - 20f), contentHeight);
            m_Scroll = GUI.BeginScrollView(view, m_Scroll, content);

            if (total > 0)
            {
                int first = Mathf.Clamp(Mathf.FloorToInt(m_Scroll.y / RowHeight) - 1, 0, total - 1);
                int visible = Mathf.CeilToInt(view.height / RowHeight) + 2;
                int last = Mathf.Min(total - 1, first + visible);
                for (int i = first; i <= last; i++)
                {
                    drawRow(i, new Rect(0f, i * RowHeight, content.width, RowHeight));
                }
            }

            GUI.EndScrollView();

            // 内容比可视区短时清掉残留滚动，否则切到小结果集后会停在空白处。
            if (contentHeight <= view.height)
            {
                m_Scroll = Vector2.zero;
            }
        }

        /// <summary>按固定列宽画一行：宽度列表长度不足时该列自动拉伸。</summary>
        public static void DrawRow(Rect row, string[] cells, float[] widths, GUIStyle style = null)
        {
            if (cells == null || cells.Length == 0)
            {
                return;
            }

            GUIStyle used = style ?? EditorStyles.miniLabel;
            float x = row.x;
            float remaining = row.width;
            for (int i = 0; i < cells.Length; i++)
            {
                float width = widths != null && i < widths.Length && widths[i] > 0f
                    ? widths[i]
                    : Mathf.Max(0f, remaining);
                var cell = new Rect(x, row.y, width, row.height);
                GUI.Label(cell, cells[i] ?? string.Empty, used);

                // 样式自带内边距，列宽再加 4 像素才不会挤在一起。
                x += width + 4f;
                remaining = Mathf.Max(0f, row.width - (x - row.x));
            }
        }
    }
}
