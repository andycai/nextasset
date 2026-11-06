using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Build;
using NextAsset.Manifest;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor
{
    /// <summary>
    /// 构建报告窗口：载入 build-report.json，按概览、资源包、资源、冗余四个视图展示构建结论。
    /// 报告只读，不修改工程；资源列表最多显示 500 行，避免超大工程卡住 IMGUI。
    /// </summary>
    public sealed class ReporterWindow : EditorWindow
    {
        [MenuItem("NextAsset/Reporter Window", false, 101)]
        public static void Open()
        {
            var window = GetWindow<ReporterWindow>("NextAsset Reporter");
            window.minSize = new Vector2(680, 480);
        }

        /// <summary>打开报告窗口并载入指定报告；载入失败时保留窗口并给出告警。</summary>
        public static void OpenWith(string reportPath)
        {
            var window = GetWindow<ReporterWindow>("NextAsset Reporter");
            window.LoadReport(reportPath);
            window.Repaint();
        }

        private static readonly string[] s_Views = { "概览", "资源包", "资源", "冗余" };

        private readonly VirtualListState m_BundleList = new VirtualListState(320f);
        private readonly VirtualListState m_AssetList = new VirtualListState(320f);
        private readonly VirtualListState m_RedundancyList = new VirtualListState(240f);

        // 过滤结果缓存：OnGUI 每次鼠标移动都会跑，把过滤写在 Draw 里就是每帧全量 O(n)。
        private readonly EditorRowFilter m_BundleRows = new EditorRowFilter();
        private readonly EditorRowFilter m_AssetRows = new EditorRowFilter();
        private readonly EditorRowFilter m_RedundancyRows = new EditorRowFilter();

        private BuildReport m_Report;
        private string m_ReportPath = string.Empty;
        private string m_Search = string.Empty;
        private int m_View;
        private Vector2 m_Scroll;

        private void OnEnable()
        {
            if (m_Report == null)
            {
                LoadLatest();
            }
        }

        private void OnGUI()
        {
            DrawToolbar();
            if (m_Report == null)
            {
                EditorGUILayout.HelpBox(
                    "尚未载入构建报告。先执行一次构建，或导入交付目录下的 <包名>_<版本>.report。",
                    MessageType.Info);
                return;
            }

            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            switch (m_View)
            {
                case 1:
                    DrawBundles();
                    break;
                case 2:
                    DrawAssets();
                    break;
                case 3:
                    DrawRedundancies();
                    break;
                default:
                    DrawSummary();
                    break;
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("载入最新", EditorStyles.toolbarButton, GUILayout.Width(70f)))
                {
                    LoadLatest();
                }

                if (GUILayout.Button("导入…", EditorStyles.toolbarButton, GUILayout.Width(56f)))
                {
                    ImportReport();
                }

                m_View = GUILayout.Toolbar(m_View, s_Views, EditorStyles.toolbarButton, GUILayout.Width(260f));
                GUILayout.FlexibleSpace();
                m_Search = GUILayout.TextField(m_Search ?? string.Empty, EditorStyles.toolbarTextField, GUILayout.Width(180f));
                if (GUILayout.Button("清空", EditorStyles.toolbarButton, GUILayout.Width(44f)))
                {
                    m_Search = string.Empty;
                }
            }

            if (!string.IsNullOrEmpty(m_ReportPath))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(
                        BuildPaths.ToProjectRelative(m_ReportPath), EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("打开输出目录", GUILayout.Width(96f)))
                    {
                        string directory = Path.GetDirectoryName(m_ReportPath);
                        if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                        {
                            EditorUtility.RevealInFinder(directory);
                        }
                    }
                }
            }
        }

        private void DrawSummary()
        {
            EditorGuiKit.Section("构建概要");
            Row("包名", m_Report.PackageName);
            Row("包版本", m_Report.PackageVersion);
            if (!string.IsNullOrEmpty(m_Report.PackageNote))
            {
                Row("包备注", m_Report.PackageNote);
            }

            Row("构建管线", m_Report.Pipeline);
            Row("目标平台", m_Report.BuildTarget);
            Row("Unity 版本", m_Report.UnityVersion);
            Row("命名样式", m_Report.FileNameStyle);
            Row("压缩方式", m_Report.Compression);
            Row("构建时间", m_Report.BuildTimeUtc);
            Row("构建耗时", EditorGuiKit.FormatSeconds(m_Report.BuildSeconds));
            Row("资源总数", m_Report.AssetCount.ToString());
            Row("包体总数", m_Report.BundleCount.ToString());
            Row("资源源大小", EditorGuiKit.FormatBytes(m_Report.TotalAssetBytes));
            Row("包体总大小", EditorGuiKit.FormatBytes(m_Report.TotalBundleBytes));
            Row("关键标签", m_Report.CriticalTag);
            Row("关键资源占比", m_Report.CriticalBudgetRatio.ToString("0.###"));
            Row("冗余资源数", m_Report.Redundancies.Count.ToString());

            if (m_Report.CriticalBudgetExceeded)
            {
                EditorGUILayout.HelpBox("关键资源体积占比超过配置阈值。", MessageType.Warning);
            }
        }

        private void DrawBundles()
        {
            EditorGuiKit.Section("资源包（" + m_Report.Bundles.Count + "）");

            // 行数不设上限：虚拟列表只画可视区，换成按可视区渲染才能既快又不丢行。
            m_BundleRows.Ensure(
                m_Report,
                m_Search,
                m_Report.Bundles.Count,
                i => Matches(m_Search, m_Report.Bundles[i].BundleName));

            DrawHeader(new[] { "包名", "交付文件名", "大小", "资源数", "CRC32", "标签" }, new[] { 0f, 0f, 80f, 56f, 76f, 100f });
            m_BundleList.Draw(m_BundleRows.Rows.Count, DrawBundleRow);
            if (m_BundleRows.Rows.Count == 0)
            {
                EditorGuiKit.Hint("没有匹配的包。");
            }
        }

        private void DrawBundleRow(int index, Rect row)
        {
            BuildReportBundle bundle = m_Report.Bundles[m_BundleRows.Rows[index]];
            VirtualListState.DrawRow(
                row,
                new[]
                {
                    bundle.BundleName,
                    bundle.FileName,
                    EditorGuiKit.FormatBytes(bundle.Size),
                    bundle.AssetCount.ToString(),
                    bundle.FileCrc.ToString("x8"),
                    bundle.Tags,
                },
                new[] { 200f, 200f, 80f, 56f, 76f, 100f },
                EditorStyles.label);
        }

        private void DrawAssets()
        {
            EditorGuiKit.Section("资源（" + m_Report.Assets.Count + "）");

            m_AssetRows.Ensure(
                m_Report,
                m_Search,
                m_Report.Assets.Count,
                i => Matches(m_Search, m_Report.Assets[i].Address)
                    || Matches(m_Search, m_Report.Assets[i].ProjectPath));

            DrawHeader(new[] { "寻址键", "工程路径", "所属包", "大小" }, new[] { 0f, 0f, 0f, 80f });
            m_AssetList.Draw(m_AssetRows.Rows.Count, DrawAssetRow);
            if (m_AssetRows.Rows.Count == 0)
            {
                EditorGuiKit.Hint("没有匹配的资源。");
            }
        }

        private void DrawAssetRow(int index, Rect row)
        {
            BuildReportAsset asset = m_Report.Assets[m_AssetRows.Rows[index]];
            VirtualListState.DrawRow(
                row,
                new[] { asset.Address, asset.ProjectPath, asset.BundleName, EditorGuiKit.FormatBytes(asset.Size) },
                new[] { 200f, 260f, 140f, 80f },
                EditorStyles.label);
        }

        private void DrawRedundancies()
        {
            EditorGuiKit.Section("冗余资源（" + m_Report.Redundancies.Count + "）");
            if (m_Report.Redundancies.Count == 0)
            {
                EditorGuiKit.Hint("没有被两个及以上包共同依赖的资源。");
                return;
            }

            m_RedundancyRows.Ensure(
                m_Report,
                m_Search,
                m_Report.Redundancies.Count,
                i => Matches(m_Search, m_Report.Redundancies[i].ProjectPath));

            // 冗余条目数量通常很小，但同样不该每帧重新匹配：保持与另两个列表同一节拍。
            for (int r = 0; r < m_RedundancyRows.Rows.Count; r++)
            {
                BuildReportRedundancy entry = m_Report.Redundancies[m_RedundancyRows.Rows[r]];
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.SelectableLabel(
                        entry.ProjectPath, EditorStyles.label, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                    EditorGUILayout.LabelField(entry.DependentBundleCount.ToString(), GUILayout.Width(90f));
                    EditorGUILayout.LabelField(entry.BundleNames, EditorStyles.miniLabel);
                }
            }

            if (m_RedundancyRows.Rows.Count == 0)
            {
                EditorGuiKit.Hint("没有匹配的冗余资源。");
            }
        }

        private static void DrawHeader(string[] columns, float[] widths)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                for (int i = 0; i < columns.Length; i++)
                {
                    if (widths[i] > 0f)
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

        private static void Row(string label, string value)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(label, GUILayout.Width(110f));
                EditorGUILayout.SelectableLabel(
                    value ?? string.Empty,
                    EditorStyles.label,
                    GUILayout.Height(EditorGUIUtility.singleLineHeight));
            }
        }

        private static bool Matches(string search, string value)
        {
            return string.IsNullOrEmpty(search)
                || (value != null && value.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private void LoadLatest()
        {
            BuildSettings settings = BuildSettingsUtility.Find();
            if (settings == null)
            {
                m_Report = null;
                m_ReportPath = string.Empty;
                return;
            }

            // 报告名带包名与版本，无法拼出固定路径：在构建输出根下按修改时间取最新一份。
            string reportPath = FindLatestReport();
            if (!string.IsNullOrEmpty(reportPath))
            {
                LoadReport(reportPath);
            }
            else
            {
                m_Report = null;
                m_ReportPath = string.Empty;
            }
        }

        /// <summary>在构建输出根下找最近写出的构建报告；没有构建产物时返回空串。</summary>
        private static string FindLatestReport()
        {
            string root = Path.Combine(BuildPaths.ProjectRoot, BuildPaths.OutputRootName);
            if (!Directory.Exists(root))
            {
                return string.Empty;
            }

            string best = string.Empty;
            DateTime bestTime = DateTime.MinValue;
            string[] files = Directory.GetFiles(root, "*" + PackageFileNaming.BuildReportExtension, SearchOption.AllDirectories);
            for (int i = 0; i < files.Length; i++)
            {
                DateTime time = File.GetLastWriteTimeUtc(files[i]);
                if (time > bestTime)
                {
                    bestTime = time;
                    best = files[i];
                }
            }

            return best;
        }

        private void LoadReport(string path)
        {
            if (BuildReport.TryRead(path, out BuildReport report, out string error))
            {
                m_Report = report;
                m_ReportPath = path;
                return;
            }

            Debug.LogWarning("[NextAsset] " + error);
        }

        private void ImportReport()
        {
            string path = EditorUtility.OpenFilePanel("导入构建报告", BuildPaths.ProjectRoot, "report");
            if (!string.IsNullOrEmpty(path))
            {
                LoadReport(path);
            }
        }
    }
}
