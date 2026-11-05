using System;
using System.Collections.Generic;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor
{
    /// <summary>
    /// 构建窗口：选择构建设置资产与构建管线，执行构建、收集预览、清理，并展示阶段耗时、产物路径与日志。
    /// 构建是同步的，进度通过编辑器进度条呈现；构建期间所有会改动产物的按钮禁用。
    /// </summary>
    public sealed class BuilderWindow : EditorWindow
    {
        [MenuItem("NextAsset/Builder Window", false, 100)]
        public static void Open()
        {
            var window = GetWindow<BuilderWindow>("NextAsset Builder");
            window.minSize = new Vector2(580, 560);
        }

        private BuildSettings m_Settings;
        private Vector2 m_Scroll;
        private Vector2 m_LogScroll;
        private readonly List<string> m_Log = new List<string>();
        private BuildResult m_Result;
        private CollectResult m_Preview;
        private bool m_Busy;

        private void OnEnable()
        {
            // 打开窗口不创建资产：只在用户点「创建」时落盘，避免打开窗口就改动工程。
            m_Settings = BuildSettingsUtility.Find();
        }

        private void OnGUI()
        {
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            DrawSettings();
            DrawActions();
            DrawPreview();
            DrawResult();
            DrawLog();
            EditorGUILayout.EndScrollView();
        }

        private void DrawSettings()
        {
            EditorGuiKit.Section("构建设置");
            if (m_Settings == null)
            {
                EditorGUILayout.HelpBox("未找到构建设置资产。", MessageType.Warning);
                if (GUILayout.Button("创建默认构建设置资产"))
                {
                    m_Settings = BuildSettingsUtility.FindOrCreate();
                }

                return;
            }

            EditorGUI.BeginChangeCheck();
            m_Settings = (BuildSettings)EditorGUILayout.ObjectField(
                "设置资产", m_Settings, typeof(BuildSettings), false);
            if (m_Settings == null)
            {
                EditorGUI.EndChangeCheck();
                return;
            }

            m_Settings.CollectorConfig = (CollectorConfig)EditorGUILayout.ObjectField(
                "收集配置", m_Settings.CollectorConfig, typeof(CollectorConfig), false);
            if (m_Settings.CollectorConfig == null)
            {
                EditorGUILayout.HelpBox("未选择 CollectorConfig：可先打开 NextAsset/Collector Window 创建并配置收集组。", MessageType.Info);
            }
            else
            {
                // 包名就是收集包名：从配置里的包列表选，避免手打出一个不存在的包。
                // 包名就是收集包名：从配置里的包列表选，避免手打出一个不存在的包。
                // 设置里的包名不在列表时直接对齐到首项，否则界面显示的包与实际要构建的包会不一致。
                IReadOnlyList<CollectorPackage> packages = m_Settings.CollectorConfig.Packages;
                var names = new string[packages.Count];
                int selected = -1;
                for (int i = 0; i < packages.Count; i++)
                {
                    names[i] = packages[i].Name;
                    if (string.Equals(packages[i].Name, m_Settings.PackageName, StringComparison.Ordinal))
                    {
                        selected = i;
                    }
                }

                if (selected < 0)
                {
                    selected = 0;
                    if (names.Length > 0)
                    {
                        m_Settings.PackageName = names[0];
                    }
                }

                int index = EditorGUILayout.Popup("收集包", selected, names);
                if (index != selected && index >= 0 && index < names.Length)
                {
                    m_Settings.PackageName = names[index];
                }
            }

            m_Settings.PackageName = EditorGUILayout.TextField("包名", m_Settings.PackageName);
            m_Settings.PackageVersion = EditorGUILayout.TextField("包版本", m_Settings.PackageVersion);
            m_Settings.Note = EditorGUILayout.TextField("包备注", m_Settings.Note);

            int pipelineIndex = IndexOfPipeline(m_Settings.PipelineName);
            pipelineIndex = EditorGUILayout.Popup("构建管线", pipelineIndex, ToDisplayNames(BuildPipelineCatalog.Names));
            m_Settings.PipelineName = BuildPipelineCatalog.Names[pipelineIndex];
            EditorGuiKit.Hint(DescribePipeline(m_Settings.PipelineName));

            using (new EditorGUILayout.HorizontalScope())
            {
                m_Settings.OutputDirectory = EditorGUILayout.TextField("输出目录", m_Settings.OutputDirectory);
                if (GUILayout.Button("默认", GUILayout.Width(48f)))
                {
                    m_Settings.OutputDirectory = string.Empty;
                }

                if (GUILayout.Button("选择", GUILayout.Width(48f)))
                {
                    string selected = EditorUtility.OpenFolderPanel("选择输出目录", BuildPaths.ProjectRoot, string.Empty);
                    if (!string.IsNullOrEmpty(selected))
                    {
                        m_Settings.OutputDirectory = selected;
                    }
                }
            }

            m_Settings.Compression = (EBundleCompression)EditorGUILayout.EnumPopup("压缩方式", m_Settings.Compression);
            m_Settings.FileNameStyle = (EFileNameStyle)EditorGUILayout.EnumPopup("包体命名", m_Settings.FileNameStyle);
            EditorGuiKit.Hint("包名：AB 文件名即包名；包名+哈希：内容变化换文件名，适合 CDN；哈希名：只用内容哈希。");
            m_Settings.CleanOutput = EditorGUILayout.Toggle("构建前清空输出", m_Settings.CleanOutput);
            m_Settings.ClearBuildCache = EditorGUILayout.Toggle("清空构建缓存", m_Settings.ClearBuildCache);
            EditorGuiKit.Hint("关闭时复用 OutputCache 做增量构建；开启时整包重建。");
            m_Settings.BundledCopyOption = (EBundledCopyOption)EditorGUILayout.EnumPopup(
                "首包拷贝", m_Settings.BundledCopyOption);
            if (BundledCopyOptions.IsByTags(m_Settings.BundledCopyOption))
            {
                m_Settings.BundledCopyTags = EditorGUILayout.TextField("拷贝标签", m_Settings.BundledCopyTags);
                EditorGuiKit.Hint("分号分隔，命中任一标签的包会被拷贝到内置目录。");
            }

            m_Settings.VerifyBuildResult = EditorGUILayout.Toggle("校验构建结果", m_Settings.VerifyBuildResult);
            m_Settings.UseAssetDependencyDB = EditorGUILayout.Toggle("依赖缓存库", m_Settings.UseAssetDependencyDB);
            m_Settings.PackSharedAssetsAlone = EditorGUILayout.Toggle("共享资源独立成包", m_Settings.PackSharedAssetsAlone);

            IReadOnlyList<string> bundleEncryptors = EncryptionCatalog.BundleEncryptorNames;
            m_Settings.BundleEncryptorName = SelectFrom(
                "包体加密", bundleEncryptors, m_Settings.BundleEncryptorName);
            IReadOnlyList<string> manifestEncryptors = EncryptionCatalog.ManifestEncryptorNames;
            m_Settings.ManifestEncryptorName = SelectFrom(
                "清单加密", manifestEncryptors, m_Settings.ManifestEncryptorName);

            if (EditorGUI.EndChangeCheck())
            {
                EditorUtility.SetDirty(m_Settings);
            }

            EditorGuiKit.Hint("目标平台: " + EditorUserBuildSettings.activeBuildTarget
                + "（随 Build Settings 切换，构建前请确认）");
            EditorGuiKit.Hint("输出目录必须位于工程内；工程外的目录会被清理安全边界拒绝，避免误删。");
            EditorGuiKit.PathRow("包根目录", m_Settings.ResolveOutputDirectory());
            EditorGuiKit.Hint("包根下 OutputCache 放引擎中间产物，<版本> 目录放交付产物。");
            if (m_Settings.CopyToStreamingAssets)
            {
                EditorGuiKit.PathRow("内置目录", m_Settings.ResolveStreamingAssetsDirectory());
            }
        }

        /// <summary>在候选列表里按名称选中一项；当前值不在列表里时回落到首项。</summary>
        private static string SelectFrom(string label, IReadOnlyList<string> names, string current)
        {
            if (names == null || names.Count == 0)
            {
                return current;
            }

            int index = 0;
            var array = new string[names.Count];
            for (int i = 0; i < names.Count; i++)
            {
                array[i] = names[i];
                if (string.Equals(names[i], current, System.StringComparison.Ordinal))
                {
                    index = i;
                }
            }

            return array[EditorGUILayout.Popup(label, index, array)];
        }

        private void DrawActions()
        {
            EditorGuiKit.Section("操作");
            using (new EditorGUI.DisabledScope(m_Busy || m_Settings == null || m_Settings.CollectorConfig == null))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("构建", GUILayout.Height(28f)))
                    {
                        RunBuild();
                    }

                    if (GUILayout.Button("构建全部包", GUILayout.Height(28f)))
                    {
                        RunBuildAll();
                    }

                    if (GUILayout.Button("收集预览", GUILayout.Height(28f)))
                    {
                        RunPreview();
                    }

                    if (GUILayout.Button("清理", GUILayout.Height(28f)))
                    {
                        RunClean();
                    }
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(m_Settings == null))
                {
                    if (GUILayout.Button("打开输出目录"))
                    {
                        Reveal(m_Settings.ResolveOutputDirectory());
                    }

                    if (GUILayout.Button("打开内置目录"))
                    {
                        Reveal(m_Settings.ResolveStreamingAssetsDirectory());
                    }
                }

                using (new EditorGUI.DisabledScope(m_Result == null || string.IsNullOrEmpty(m_Result.ReportPath)))
                {
                    if (GUILayout.Button("打开报告"))
                    {
                        ReporterWindow.OpenWith(m_Result.ReportPath);
                    }
                }
            }

            if (m_Busy)
            {
                EditorGUILayout.HelpBox("构建进行中…", MessageType.Info);
            }
        }

        private void DrawPreview()
        {
            if (m_Preview == null)
            {
                return;
            }

            EditorGuiKit.Section("收集预览");
            if (!m_Preview.Success)
            {
                EditorGUILayout.HelpBox("收集失败: " + m_Preview.ErrorMessage, MessageType.Error);
                return;
            }

            EditorGUILayout.LabelField(
                "资源 " + m_Preview.Assets.Count
                + " / 包 " + m_Preview.Bundles.Count
                + " / 范围外依赖 " + m_Preview.OutOfScopeAssets.Count
                + " / 跨包共享 " + m_Preview.SharedAssets.Count);
            int shown = Mathf.Min(m_Preview.Bundles.Count, 40);
            for (int i = 0; i < shown; i++)
            {
                CollectedBundle bundle = m_Preview.Bundles[i];
                EditorGUILayout.LabelField(
                    "  " + bundle.BundleName + "（" + bundle.AssetPaths.Count + " 个资源）",
                    EditorStyles.miniLabel);
            }

            if (m_Preview.Bundles.Count > shown)
            {
                EditorGuiKit.Hint("… 另有 " + (m_Preview.Bundles.Count - shown) + " 个包未显示");
            }
        }

        private void DrawResult()
        {
            if (m_Result == null)
            {
                return;
            }

            EditorGuiKit.Section("构建结论");
            if (m_Result.Success)
            {
                EditorGUILayout.HelpBox(
                    "构建成功：" + m_Result.Bundles.Count + " 个包，总大小 "
                    + EditorGuiKit.FormatBytes(m_Result.TotalBundleBytes) + "，耗时 "
                    + EditorGuiKit.FormatSeconds(m_Result.TotalSeconds),
                    MessageType.Info);
            }
            else
            {
                EditorGUILayout.HelpBox("构建失败: " + m_Result.ErrorMessage, MessageType.Error);
            }

            for (int i = 0; i < m_Result.Stages.Count; i++)
            {
                BuildStage stage = m_Result.Stages[i];
                EditorGUILayout.LabelField(
                    "  " + stage.Name + " · " + EditorGuiKit.FormatSeconds(stage.Seconds) + " · " + stage.Note,
                    EditorStyles.miniLabel);
            }

            if (!string.IsNullOrEmpty(m_Result.OutputDirectory))
            {
                EditorGuiKit.PathRow("输出目录", m_Result.OutputDirectory);
            }

            if (!string.IsNullOrEmpty(m_Result.ManifestPath))
            {
                EditorGuiKit.Hint("清单: " + BuildPaths.ToProjectRelative(m_Result.ManifestPath));
            }

            if (!string.IsNullOrEmpty(m_Result.ReportPath))
            {
                EditorGuiKit.Hint("报告: " + BuildPaths.ToProjectRelative(m_Result.ReportPath));
            }

            if (!string.IsNullOrEmpty(m_Result.StreamingAssetsDirectory))
            {
                EditorGuiKit.PathRow("已拷贝到", m_Result.StreamingAssetsDirectory);
            }
        }

        private void DrawLog()
        {
            if (m_Log.Count == 0)
            {
                return;
            }

            EditorGuiKit.Section("日志");
            using (var scope = new EditorGUILayout.ScrollViewScope(m_LogScroll, GUILayout.Height(120f)))
            {
                m_LogScroll = scope.scrollPosition;
                for (int i = 0; i < m_Log.Count; i++)
                {
                    EditorGUILayout.LabelField(m_Log[i], EditorStyles.miniLabel);
                }
            }
        }

        private void RunBuild()
        {
            BuildParameters parameters = m_Settings.CreateParameters();
            string pipelineName = m_Settings.PipelineName;
            if (!EditorUtility.DisplayDialog(
                    "NextAsset 构建",
                    "管线: " + pipelineName + "\n输出: " + parameters.OutputDirectory + "\n\n开始构建？",
                    "开始",
                    "取消"))
            {
                return;
            }

            m_Busy = true;
            m_Result = null;
            m_Log.Clear();
            var progress = new WindowBuildProgress(this);
            try
            {
                m_Result = BuildRunner.Run(parameters, pipelineName, progress);
                m_Log.Add(m_Result.Success ? "构建成功" : "构建失败: " + m_Result.ErrorMessage);
            }
            catch (Exception exception)
            {
                m_Result = BuildResult.Fail("构建异常: " + exception.Message);
                m_Log.Add(m_Result.ErrorMessage);
            }
            finally
            {
                m_Busy = false;
                EditorUtility.ClearProgressBar();
                AssetDatabase.Refresh();
            }
        }

        /// <summary>
        /// 构建收集配置里的每一个启用包。逐个点构建容易漏包，漏包在线上就是缺资源；
        /// 这里一次跑完，任何一个包失败都不阻断后续包，并在日志里逐包列出结果。
        /// </summary>
        private void RunBuildAll()
        {
            string pipelineName = m_Settings.PipelineName;
            IReadOnlyList<CollectorPackage> packages = m_Settings.CollectorConfig.Packages;
            if (!EditorUtility.DisplayDialog(
                    "NextAsset 构建全部包",
                    "管线: " + pipelineName + "\n收集包: " + packages.Count + " \n\n开始构建？",
                    "开始",
                    "取消"))
            {
                return;
            }

            m_Busy = true;
            m_Result = null;
            m_Log.Clear();
            var progress = new WindowBuildProgress(this);
            int succeeded = 0;
            var failures = new List<string>();
            try
            {
                List<BuildResult> results = BuildRunner.RunAll(m_Settings, pipelineName, progress);
                for (int i = 0; i < results.Count; i++)
                {
                    BuildResult result = results[i];
                    string packageName = result.Manifest != null ? result.Manifest.PackageName : "?";
                    if (result.Success)
                    {
                        succeeded++;
                        m_Log.Add(packageName + ": 成功 → " + result.OutputDirectory);
                        if (m_Result == null)
                        {
                            m_Result = result;
                        }
                    }
                    else
                    {
                        failures.Add(packageName);
                        m_Log.Add(packageName + ": 失败 → " + result.ErrorMessage);
                    }
                }

                m_Log.Add("全部包构建完成: " + succeeded + " 成功 / " + failures.Count + " 失败");
            }
            catch (Exception exception)
            {
                m_Log.Add("构建异常: " + exception.Message);
            }
            finally
            {
                m_Busy = false;
                EditorUtility.ClearProgressBar();
                AssetDatabase.Refresh();
            }
        }

        private void RunPreview()
        {
            try
            {
                BuildParameters parameters = m_Settings.CreateParameters();
                m_Preview = CollectorRunner.Run(parameters.Config, parameters.Context);
                m_Log.Add(m_Preview.Success
                    ? "收集预览: " + m_Preview.Bundles.Count + " 个包 / " + m_Preview.Assets.Count + " 个资源"
                    : "收集预览失败: " + m_Preview.ErrorMessage);
            }
            catch (Exception exception)
            {
                m_Log.Add("收集预览异常: " + exception.Message);
            }
        }

        private void RunClean()
        {
            if (!EditorUtility.DisplayDialog("NextAsset 清理", "删除输出目录、内置目录与模拟清单缓存？", "删除", "取消"))
            {
                return;
            }

            try
            {
                List<string> removed = BuildRunner.Clean(m_Settings.CreateParameters());
                m_Log.Add(removed.Count == 0 ? "没有需要清理的产物" : "已清理: " + string.Join(", ", removed));
                m_Preview = null;
                AssetDatabase.Refresh();
            }
            catch (Exception exception)
            {
                m_Log.Add("清理失败: " + exception.Message);
            }
        }

        private void AppendLog(string line)
        {
            if (!string.IsNullOrEmpty(line))
            {
                m_Log.Add(line);
            }
        }

        private static void Reveal(string path)
        {
            if (!string.IsNullOrEmpty(path) && System.IO.Directory.Exists(path))
            {
                EditorUtility.RevealInFinder(path);
            }
        }

        private static int IndexOfPipeline(string pipelineName)
        {
            IReadOnlyList<string> names = BuildPipelineCatalog.Names;
            for (int i = 0; i < names.Count; i++)
            {
                if (string.Equals(names[i], pipelineName, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return 0;
        }

        private static string[] ToDisplayNames(IReadOnlyList<string> names)
        {
            var display = new string[names.Count];
            for (int i = 0; i < names.Count; i++)
            {
                display[i] = names[i];
            }

            return display;
        }

        private static string DescribePipeline(string pipelineName)
        {
            switch (pipelineName)
            {
                case BuildPipelineCatalog.EditorSimulateName:
                    return "编辑器模拟：只生成模拟清单与时间戳缓存，不产生包体，用于编辑器内直接加载工程资源。";
                case BuildPipelineCatalog.AssetBundleName:
                    return "真机构建：整批写出 AssetBundle、清单、版本记录、哈希与报告，可拷贝到内置目录供离线模式读取。";
                case BuildPipelineCatalog.ScriptableBundleName:
                    return "真机构建（可脚本化构建管线）：产物与 AssetBundle 一致，额外启用内容寻址缓存与逐任务可插拔，适合大工程缩短构建时间。";
                default:
                    return string.Empty;
            }
        }

        private sealed class WindowBuildProgress : IBuildProgress
        {
            private readonly BuilderWindow m_Window;

            public WindowBuildProgress(BuilderWindow window)
            {
                m_Window = window;
            }

            public void Stage(string stageName, string detail)
            {
                m_Window.AppendLog("[" + stageName + "] " + detail);
                EditorUtility.DisplayProgressBar("NextAsset 构建", stageName + " · " + detail, 0f);
            }

            public void Progress(float progress, string info)
            {
                EditorUtility.DisplayProgressBar("NextAsset 构建", info, Mathf.Clamp01(progress));
            }
        }
    }
}
