using System.Collections.Generic;
using NextAsset.Editor.Build;
using NextAsset.Loading;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor
{
    /// <summary>
    /// 运行时调试窗口：把 <see cref="PackageDiagnostics"/> 的文本转储变成可点开看的状态表。
    /// 只能靠日志排障时，「这个包体为什么没释放」「下载卡在哪个包」要在几十行日志里翻；
    /// 这里直接列包 → Bundle → 下载任务，失败项可只看失败并一键复制。
    /// 只读消费运行时诊断，不改运行时状态，不引用任何平台符号。
    /// </summary>
    public sealed class DebuggerWindow : EditorWindow
    {
        [MenuItem("NextAsset/Debugger Window", false, 102)]
        public static void Open()
        {
            var window = GetWindow<DebuggerWindow>("NextAsset Debugger");
            window.minSize = new Vector2(680, 480);
        }

        private readonly VirtualListState m_BundleList = new VirtualListState(300f);
        private readonly DebuggerRemotePanel m_Remote = new DebuggerRemotePanel();
        private readonly List<ResourcePackage> m_Packages = new List<ResourcePackage>();
        private readonly List<string> m_PackageNames = new List<string>();
        private readonly List<BundleDump> m_Bundles = new List<BundleDump>();
        private bool m_FailuresOnly;
        private int m_PackageIndex;
        private ResourcePackage m_Package;
        private string m_DumpText = string.Empty;
        private double m_NextRefresh;
        private bool m_AutoRefresh = true;

        private void OnEnable()
        {
            EditorApplication.update += OnEditorUpdate;
            RefreshPackages();
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
        }

        private void OnEditorUpdate()
        {
            if (!m_AutoRefresh || EditorApplication.timeSinceStartup < m_NextRefresh)
            {
                return;
            }

            m_NextRefresh = EditorApplication.timeSinceStartup + 0.5;
            if (Application.isPlaying)
            {
                Refresh();
                Repaint();
            }
        }

        private void OnGUI()
        {
            m_Remote.Draw();
            DrawToolbar();
            if (m_Package == null)
            {
                EditorGUILayout.HelpBox(
                    "没有正在运行的包。进入 Play 模式并初始化包后，这里会显示包、Bundle 与下载任务的状态。",
                    MessageType.Info);
                return;
            }

            DrawPackageSummary();
            EditorGuiKit.Section("包体（" + m_Bundles.Count + "）");
            m_BundleList.Draw(m_Bundles.Count, DrawBundleRow);
            if (m_Bundles.Count == 0)
            {
                EditorGuiKit.Hint(m_FailuresOnly ? "没有失败的包体。" : "这个包还没有开始加载任何包体。");
            }

            EditorGuiKit.Section("转储");
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("复制转储", GUILayout.Width(80f)))
                {
                    EditorGUIUtility.systemCopyBuffer = m_DumpText ?? string.Empty;
                }

                if (GUILayout.Button("刷新", GUILayout.Width(56f)))
                {
                    Refresh();
                }
            }

            EditorGUILayout.TextArea(m_DumpText ?? string.Empty, GUILayout.MinHeight(120f));
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("刷新", EditorStyles.toolbarButton, GUILayout.Width(48f)))
                {
                    RefreshPackages();
                }

                if (m_PackageNames.Count > 0)
                {
                    int selected = Mathf.Clamp(m_PackageIndex, 0, m_PackageNames.Count - 1);
                    int index = EditorGUILayout.Popup(selected, m_PackageNames.ToArray(), EditorStyles.toolbarPopup, GUILayout.Width(160f));
                    if (index != selected)
                    {
                        m_PackageIndex = index;
                        m_Package = m_Packages[m_PackageIndex];
                        Refresh();
                    }
                }

                m_FailuresOnly = GUILayout.Toggle(m_FailuresOnly, "只看失败", EditorStyles.toolbarButton, GUILayout.Width(72f));
                m_AutoRefresh = GUILayout.Toggle(m_AutoRefresh, "自动刷新", EditorStyles.toolbarButton, GUILayout.Width(72f));
                GUILayout.FlexibleSpace();
                GUILayout.Label(
                    Application.isPlaying ? "Play 模式" : "编辑模式（仅编辑器模拟有数据）",
                    EditorStyles.miniLabel);
            }
        }

        private void DrawPackageSummary()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("包名", m_Package.PackageName ?? "<null>", GUILayout.Width(200f));
                EditorGUILayout.LabelField("模式", m_Package.Mode.ToString(), GUILayout.Width(160f));
                EditorGUILayout.LabelField("提供者", m_Package.ProviderCount.ToString(), GUILayout.Width(120f));
                EditorGUILayout.LabelField(
                    "待处理 " + m_Package.Scheduler.PendingCount + " / 运行中 " + m_Package.Scheduler.RunningCount,
                    GUILayout.Width(160f));
            }
        }

        private void DrawBundleRow(int index, Rect row)
        {
            BundleDump dump = m_Bundles[index];
            string state = dump.IsFailed
                ? "失败"
                : dump.IsLoaded ? "已加载" : "未加载";
            VirtualListState.DrawRow(
                row,
                new[]
                {
                    dump.BundleName ?? string.Empty,
                    dump.FileName ?? string.Empty,
                    dump.ProviderCount.ToString(),
                    dump.EffectivePriority.ToString(),
                    state,
                    dump.Error ?? string.Empty,
                },
                new[] { 220f, 220f, 60f, 60f, 56f });
        }

        /// <summary>重新枚举运行时的包；包集合由 NextAssetSystem 独占，这里只读。</summary>
        private void RefreshPackages()
        {
            m_PackageNames.Clear();
            m_Packages.Clear();
            IReadOnlyList<string> names = NextAssetSystem.RegisteredPackageNames;
            for (int i = 0; i < names.Count; i++)
            {
                ResourcePackage package = NextAssetSystem.GetPackage(names[i]);
                if (package == null)
                {
                    continue;
                }

                m_PackageNames.Add(package.PackageName);
                m_Packages.Add(package);
            }

            m_PackageIndex = Mathf.Clamp(m_PackageIndex, 0, Mathf.Max(0, m_Packages.Count - 1));
            m_Package = m_Packages.Count > 0 ? m_Packages[m_PackageIndex] : null;
            Refresh();
        }

        private void Refresh()
        {
            m_Bundles.Clear();
            if (m_Package == null)
            {
                m_DumpText = "no package";
                return;
            }

            m_DumpText = PackageDiagnostics.Dump(m_Package, m_FailuresOnly);
            IReadOnlyList<BundleLoader> loaders = m_Package.Cache.Loaders;
            for (int i = 0; i < loaders.Count; i++)
            {
                BundleLoader loader = loaders[i];
                if (m_FailuresOnly && !loader.IsFailed)
                {
                    continue;
                }

                m_Bundles.Add(new BundleDump
                {
                    BundleName = loader.BundleName,
                    FileName = loader.FileName,
                    ProviderCount = loader.ProviderCount,
                    EffectivePriority = loader.EffectivePriority,
                    IsLoaded = loader.IsLoaded,
                    IsFailed = loader.IsFailed,
                    Error = loader.Error ?? string.Empty,
                });
            }
        }
    }
}
