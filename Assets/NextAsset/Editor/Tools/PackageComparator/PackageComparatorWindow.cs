using System;
using NextAsset.Editor.Build;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor.Tools
{
    /// <summary>
    /// 补丁包对比窗口：选两份交付目录，列出新增/变更/移除的包体与热更下载量。
    /// 热更前评估下载量不再需要手算。
    /// </summary>
    public sealed class PackageComparatorWindow : EditorWindow
    {
        private const string MenuPath = "NextAsset/补丁包对比";
        private const string PrefKeyPrefix = "NextAsset.PackageComparator.";

        private string m_OldDirectory = string.Empty;
        private string m_NewDirectory = string.Empty;
        private string m_PackageName = string.Empty;
        private PackageComparisonResult m_Result;
        private Vector2 m_Scroll;

        [MenuItem(MenuPath)]
        public static void Open()
        {
            var window = GetWindow<PackageComparatorWindow>("补丁包对比");
            window.minSize = new Vector2(560f, 360f);
            window.Show();
        }

        private void OnEnable()
        {
            m_OldDirectory = EditorPrefs.GetString(PrefKeyPrefix + "Old", string.Empty);
            m_NewDirectory = EditorPrefs.GetString(PrefKeyPrefix + "New", string.Empty);
            m_PackageName = EditorPrefs.GetString(PrefKeyPrefix + "Package", string.Empty);
        }

        private void OnGUI()
        {
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            DrawInputs();
            DrawActions();
            DrawResult();
            EditorGUILayout.EndScrollView();
        }

        private void DrawInputs()
        {
            EditorGUILayout.LabelField("交付目录", EditorStyles.boldLabel);
            m_OldDirectory = DirectoryField("旧版本", m_OldDirectory);
            m_NewDirectory = DirectoryField("新版本", m_NewDirectory);
            m_PackageName = EditorGUILayout.TextField(
                new GUIContent("包名", "留空时要求目录里只有一份清单"), m_PackageName);
        }

        private void DrawActions()
        {
            if (!GUILayout.Button("比较", GUILayout.Height(26f)))
            {
                return;
            }

            EditorPrefs.SetString(PrefKeyPrefix + "Old", m_OldDirectory);
            EditorPrefs.SetString(PrefKeyPrefix + "New", m_NewDirectory);
            EditorPrefs.SetString(PrefKeyPrefix + "Package", m_PackageName);

            m_Result = PackageComparator.CompareDirectories(
                m_OldDirectory,
                m_NewDirectory,
                string.IsNullOrEmpty(m_PackageName) ? null : m_PackageName);
            if (!m_Result.Success)
            {
                Debug.LogError("[NextAsset] 补丁包对比失败: " + m_Result.Error);
            }
            else
            {
                Debug.Log("[NextAsset] 补丁包对比: " + m_Result.Summary());
            }
        }

        private void DrawResult()
        {
            if (m_Result == null)
            {
                return;
            }

            EditorGUILayout.Space();
            if (!m_Result.Success)
            {
                EditorGUILayout.HelpBox(m_Result.Error, MessageType.Error);
                return;
            }

            EditorGUILayout.HelpBox(m_Result.Summary(), MessageType.Info);
            if (GUILayout.Button("复制 JSON"))
            {
                EditorGUIUtility.systemCopyBuffer = m_Result.ToJson();
                Debug.Log("[NextAsset] 对比结果已复制到剪贴板");
            }

            EditorGUILayout.LabelField("包体", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("状态  包名", "旧体积  新体积  下载");
            for (int i = 0; i < m_Result.Changes.Count; i++)
            {
                BundleChange change = m_Result.Changes[i];
                EditorGUILayout.LabelField(
                    ChangeLabel(change.Change) + "  " + change.BundleName,
                    PackageComparisonResult.FormatBytes(change.OldSize)
                    + "  " + PackageComparisonResult.FormatBytes(change.NewSize)
                    + "  " + PackageComparisonResult.FormatBytes(change.DownloadBytes));
            }
        }

        private static string ChangeLabel(EBundleChange change)
        {
            switch (change)
            {
                case EBundleChange.Added: return "新增";
                case EBundleChange.Changed: return "变更";
                default: return "移除";
            }
        }

        private static string DirectoryField(string label, string value)
        {
            EditorGUILayout.BeginHorizontal();
            value = EditorGUILayout.TextField(label, value);
            if (GUILayout.Button("...", GUILayout.Width(28f)))
            {
                string picked = EditorUtility.OpenFolderPanel(label, value, string.Empty);
                if (!string.IsNullOrEmpty(picked))
                {
                    value = BuildPaths.ToProjectRelative(picked);
                }
            }

            EditorGUILayout.EndHorizontal();
            return value;
        }
    }
}
