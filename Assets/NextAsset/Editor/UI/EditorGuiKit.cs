using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor
{
    /// <summary>
    /// NextAsset 编辑器窗口共用的 IMGUI 工具：分节、提示、只读行、表头、路径行、字节/耗时格式化与字符串列表编辑。
    /// </summary>
    internal static class EditorGuiKit
    {
        public static void Section(string title)
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        public static void Hint(string text)
        {
            if (!string.IsNullOrEmpty(text))
            {
                EditorGUILayout.LabelField(text, EditorStyles.wordWrappedMiniLabel);
            }
        }

        /// <summary>只读的「标签 / 值」行：标签定宽，值可选中复制。</summary>
        public static void ReadOnlyRow(string label, string value, float labelWidth = 110f)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(label, GUILayout.Width(labelWidth));
                EditorGUILayout.SelectableLabel(
                    value ?? string.Empty,
                    EditorStyles.label,
                    GUILayout.Height(EditorGUIUtility.singleLineHeight));
            }
        }

        /// <summary>表头行：宽度为 0 的列拉伸占满剩余宽度，其余按像素定宽。</summary>
        public static void TableHeader(string[] columns, float[] widths)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                for (int i = 0; i < columns.Length; i++)
                {
                    if (widths != null && i < widths.Length && widths[i] > 0f)
                    {
                        EditorGUILayout.LabelField(columns[i], EditorStyles.miniBoldLabel, GUILayout.Width(widths[i]));
                    }
                    else
                    {
                        EditorGUILayout.LabelField(columns[i], EditorStyles.miniBoldLabel);
                    }
                }
            }
        }

        /// <summary>只读路径行：显示路径并提供「打开」按钮；目录不存在时按钮禁用。</summary>
        public static void PathRow(string label, string path, string openLabel = "打开")
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(label);
                EditorGUILayout.SelectableLabel(
                    string.IsNullOrEmpty(path) ? "（未生成）" : path,
                    EditorStyles.textField,
                    GUILayout.Height(EditorGUIUtility.singleLineHeight));
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(path) || !Directory.Exists(path)))
                {
                    if (GUILayout.Button(openLabel, GUILayout.Width(52f)))
                    {
                        EditorUtility.RevealInFinder(path);
                    }
                }
            }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024L)
            {
                return bytes + " B";
            }

            double value = bytes / 1024.0;
            if (value < 1024.0)
            {
                return value.ToString("0.##") + " KB";
            }

            value /= 1024.0;
            return value < 1024.0 ? value.ToString("0.##") + " MB" : (value / 1024.0).ToString("0.##") + " GB";
        }

        public static string FormatSeconds(double seconds)
        {
            return seconds < 1.0 ? (seconds * 1000.0).ToString("0") + " ms" : seconds.ToString("0.##") + " s";
        }

        /// <summary>把 "a, b; c" 形式的文本拆成去空白的列表；空文本得到空数组。</summary>
        public static string[] ParseList(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return Array.Empty<string>();
            }

            var values = new List<string>();
            string[] parts = text.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string value = parts[i].Trim();
                if (value.Length > 0)
                {
                    values.Add(value);
                }
            }

            return values.ToArray();
        }

        public static string JoinList(string[] values)
        {
            return values == null ? string.Empty : string.Join(", ", values);
        }
    }
}
