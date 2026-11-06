using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor
{
    /// <summary>
    /// 收集配置窗口：创建与选择 CollectorConfig，增删/排序/编辑收集组，保存资产并执行一次收集预览。
    /// 预览只读取 AssetDatabase，不写包体、清单或任何构建产物。
    /// </summary>
    public sealed class CollectorWindow : EditorWindow
    {
        [MenuItem("NextAsset/Collector Window", false, 50)]
        public static void Open()
        {
            var window = GetWindow<CollectorWindow>("NextAsset Collector");
            window.minSize = new Vector2(620, 520);
        }

        private readonly List<CollectorConfig> m_Configs = new List<CollectorConfig>();
        private readonly List<bool> m_Expanded = new List<bool>();
        private readonly Dictionary<CollectGroup, string> m_IgnoreText = new Dictionary<CollectGroup, string>();
        private readonly Dictionary<CollectGroup, string> m_TagsText = new Dictionary<CollectGroup, string>();
        private readonly VirtualListState m_PreviewBundleList = new VirtualListState(150f);
        private readonly VirtualListState m_PreviewAssetList = new VirtualListState(220f);
        private readonly CollectorPreviewModel m_PreviewModel = new CollectorPreviewModel();
        private Vector2 m_Scroll;
        private int m_PackageIndex;
        private CollectorConfig m_Config;
        private CollectResult m_Preview;
        private string m_Status = string.Empty;
        private string m_PreviewSearch = string.Empty;
        private string m_PreviewSearchApplied = null;
        private int m_PreviewBundleIndex;

        private void OnEnable()
        {
            RefreshConfigs();
            // 撤销/重做后配置内容已变，必须重绘并丢弃预览：否则界面停在旧值，
            // 用户看到的是「撤销了但没生效」。
            Undo.undoRedoPerformed += OnUndoRedoPerformed;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedoPerformed;
        }

        private void OnUndoRedoPerformed()
        {
            m_Preview = null;
            m_PreviewModel.Bind(null);
            m_Expanded.Clear();
            Repaint();
        }

        private void OnGUI()
        {
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            DrawConfigBar();
            if (m_Config == null)
            {
                EditorGUILayout.HelpBox("工程内还没有 CollectorConfig 资产。", MessageType.Info);
                if (GUILayout.Button("新建收集配置"))
                {
                    CreateConfig();
                }

                EditorGUILayout.EndScrollView();
                return;
            }

            DrawPackages(m_Config);
            CollectorPackage current = CurrentPackage(m_Config);
            DrawGroups(m_Config, current);
            DrawActions(m_Config, current);
            DrawPreview();
            EditorGUILayout.EndScrollView();
        }

        private void DrawConfigBar()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("刷新", GUILayout.Width(56f)))
                {
                    RefreshConfigs();
                }

                if (GUILayout.Button("新建配置", GUILayout.Width(76f)))
                {
                    CreateConfig();
                }

                if (m_Configs.Count > 0)
                {
                    var names = new string[m_Configs.Count];
                    int selected = 0;
                    for (int i = 0; i < m_Configs.Count; i++)
                    {
                        names[i] = m_Configs[i].name;
                        if (ReferenceEquals(m_Configs[i], m_Config))
                        {
                            selected = i;
                        }
                    }

                    int index = EditorGUILayout.Popup(selected, names);
                    if (index != selected)
                    {
                        m_Config = m_Configs[index];
                        m_Preview = null;
                    }
                }
            }

            if (m_Config != null && !string.IsNullOrEmpty(m_Status))
            {
                EditorGuiKit.Hint(m_Status);
            }
        }

        /// <summary>
        /// 收集包列表：包名就是构建与运行期的包名，选中哪个包，下面的组列表就属于哪个包。
        /// 与 YooAsset 的 BundleCollectorWindow 一致，包是分组之上的命名容器。
        /// </summary>
        private void DrawPackages(CollectorConfig config)
        {
            EditorGuiKit.Section("收集包（" + config.Packages.Count + "）");
            if (m_PackageIndex >= config.Packages.Count)
            {
                m_PackageIndex = Mathf.Max(0, config.Packages.Count - 1);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                for (int i = 0; i < config.Packages.Count; i++)
                {
                    CollectorPackage package = config.Packages[i];
                    bool selected = i == m_PackageIndex;
                    if (GUILayout.Toggle(
                            selected, package.Name, EditorStyles.miniButton, GUILayout.MinWidth(72f)) && !selected)
                    {
                        m_PackageIndex = i;
                    }
                }

                if (GUILayout.Button("+", EditorStyles.miniButton, GUILayout.Width(24f)))
                {
                    string name = "package" + (config.Packages.Count + 1);
                    if (config.FindPackage(name) != null)
                    {
                        name = name + "_" + System.Guid.NewGuid().ToString("N").Substring(0, 4);
                    }

                    if (CollectorConfigEdit.AddPackage(config, name) != null)
                    {
                        m_PackageIndex = config.Packages.Count - 1;
                        m_Expanded.Clear();
                        MarkStatus("已添加收集包 " + name);
                    }
                }

                using (new EditorGUI.DisabledScope(config.Packages.Count <= 1))
                {
                    if (GUILayout.Button("-", EditorStyles.miniButton, GUILayout.Width(24f)))
                    {
                        string removed = config.Packages[m_PackageIndex].Name;
                        if (CollectorConfigEdit.RemovePackageAt(config, m_PackageIndex))
                        {
                            m_PackageIndex = Mathf.Max(0, m_PackageIndex - 1);
                            m_Expanded.Clear();
                            MarkStatus("已删除收集包 " + removed);
                        }
                    }
                }
            }

            CollectorPackage current = CurrentPackage(config);
            if (current == null)
            {
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                string renamed = EditorGUILayout.TextField("包名", current.Name);
                bool enabled = EditorGUILayout.ToggleLeft("启用", current.Enabled, GUILayout.Width(56f));
                if (EditorGUI.EndChangeCheck())
                {
                    // 包名必须唯一：重名时拒绝写入并给出提示，而不是静默生成两个同名包。
                    CollectorPackage existing = config.FindPackage(renamed);
                    if (!string.Equals(renamed, current.Name, StringComparison.Ordinal)
                        && (string.IsNullOrEmpty(renamed) || (existing != null && !ReferenceEquals(existing, current))))
                    {
                        m_Status = "包名不得为空或与已有包重名: " + renamed;
                    }
                    else
                    {
                        CollectorConfigEdit.RecordFieldEdit(config, "修改收集包");
                        current.Name = renamed;
                        current.Enabled = enabled;
                        MarkStatus("包名改为 " + renamed);
                    }
                }
            }

            EditorGUI.BeginChangeCheck();
            string description = EditorGUILayout.TextField("包备注", current.Description);
            if (EditorGUI.EndChangeCheck())
            {
                CollectorConfigEdit.RecordFieldEdit(config, "修改包备注");
                current.Description = description;
            }
            EditorGuiKit.Hint("包名同时是构建产物前缀与运行期包名；构建窗口按包名选择要构建的包。");
        }

        private CollectorPackage CurrentPackage(CollectorConfig config)
        {
            if (config == null || config.Packages.Count == 0)
            {
                return null;
            }

            if (m_PackageIndex < 0 || m_PackageIndex >= config.Packages.Count)
            {
                m_PackageIndex = 0;
            }

            return config.Packages[m_PackageIndex];
        }

        /// <summary>
        /// 自定义规则下拉：第一项是「（用内建）」，其余从 <see cref="CollectorRuleCatalog"/> 取。
        /// 工程里一个自定义规则都没有时不占界面——不把扩展点当成必选项推给用户。
        /// </summary>
        private static void DrawCustomRulePopup(string label, string current, IReadOnlyList<string> ruleNames, Action<string> set)
        {
            if (ruleNames.Count == 0)
            {
                return;
            }

            var options = new string[ruleNames.Count + 1];
            options[0] = "（用内建）";
            int selected = 0;
            for (int i = 0; i < ruleNames.Count; i++)
            {
                options[i + 1] = ruleNames[i];
                if (string.Equals(ruleNames[i], current, StringComparison.Ordinal))
                {
                    selected = i + 1;
                }
            }

            int index = EditorGUILayout.Popup(label, selected, options);
            set(index == 0 ? string.Empty : options[index]);
        }

        private void DrawGroups(CollectorConfig config, CollectorPackage package)
        {
            if (package == null)
            {
                return;
            }

            IReadOnlyList<CollectGroup> groups = package.Groups;
            EnsureExpanded(groups.Count);
            EditorGuiKit.Section("包 " + package.Name + " 的收集组（" + groups.Count + "）");

            int removeIndex = -1;
            int moveFrom = -1;
            int moveTo = -1;
            for (int i = 0; i < groups.Count; i++)
            {
                CollectGroup group = groups[i];
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        m_Expanded[i] = EditorGUILayout.Foldout(
                            m_Expanded[i], string.IsNullOrEmpty(group.Name) ? "(未命名)" : group.Name, true);
                        using (new EditorGUI.DisabledScope(i == 0))
                        {
                            if (GUILayout.Button("↑", GUILayout.Width(24f)))
                            {
                                moveFrom = i;
                                moveTo = i - 1;
                            }
                        }

                        using (new EditorGUI.DisabledScope(i == groups.Count - 1))
                        {
                            if (GUILayout.Button("↓", GUILayout.Width(24f)))
                            {
                                moveFrom = i;
                                moveTo = i + 1;
                            }
                        }

                        if (GUILayout.Button("删除", GUILayout.Width(48f)))
                        {
                            removeIndex = i;
                        }
                    }

                    if (m_Expanded[i])
                    {
                        DrawGroup(group);
                    }
                }
            }

            if (removeIndex >= 0)
            {
                if (config.RemoveGroupAt(removeIndex) && removeIndex < m_Expanded.Count)
                {
                    m_Expanded.RemoveAt(removeIndex);
                }

                MarkDirty(config, "已删除收集组");
            }

            if (moveFrom >= 0 && config.MoveGroup(moveFrom, moveTo))
            {
                bool expanded = m_Expanded[moveFrom];
                m_Expanded.RemoveAt(moveFrom);
                m_Expanded.Insert(moveTo, expanded);
                MarkDirty(config, "已调整收集组顺序");
            }
        }

        private void DrawGroup(CollectGroup group)
        {
            EditorGUI.BeginChangeCheck();
            group.Name = EditorGUILayout.TextField("组名", group.Name);
            group.Enabled = EditorGUILayout.Toggle("启用", group.Enabled);
            group.CollectPath = EditorGUILayout.TextField("收集路径", group.CollectPath);
            EditorGuiKit.Hint("目录（Assets/Art）或通配模式（Assets/Art/*.png）；依赖闭包内的资源会自动纳入。");

            group.PackStrategy = (EBundlePackStrategy)EditorGUILayout.EnumPopup("打包策略", group.PackStrategy);
            DrawCustomRulePopup("自定义打包规则", group.BundlePackRule, CollectorRuleCatalog.PackRuleNames,
                value => group.BundlePackRule = value);
            if (!string.IsNullOrEmpty(group.BundlePackRule))
            {
                EditorGuiKit.Hint("填了自定义规则时，上面的打包策略不再生效。");
            }

            group.AddressRule = (EAddressRule)EditorGUILayout.EnumPopup("寻址规则", group.AddressRule);
            DrawCustomRulePopup("自定义寻址规则", group.AddressRuleName, CollectorRuleCatalog.AddressRuleNames,
                value => group.AddressRuleName = value);
            if (!string.IsNullOrEmpty(group.AddressRuleName))
            {
                EditorGuiKit.Hint("填了自定义规则时，上面的寻址规则不再生效（仅对收集根资源生效）。");
            }

            if (group.AddressRule == EAddressRule.PrefixRewrite)
            {
                group.AddressPrefix = EditorGUILayout.TextField("寻址前缀", group.AddressPrefix);
            }
            else if (group.AddressRule == EAddressRule.ExplicitMapping)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    group.MappingFilePath = EditorGUILayout.TextField("映射文件", group.MappingFilePath);
                    if (GUILayout.Button("选择", GUILayout.Width(48f)))
                    {
                        string selected = EditorUtility.OpenFilePanel("选择映射文件", BuildPaths.ProjectRoot, "txt");
                        if (!string.IsNullOrEmpty(selected))
                        {
                            string relative = BuildPaths.ToProjectRelative(selected);
                            group.MappingFilePath = relative.Length > 0 ? relative : selected;
                        }
                    }
                }

                EditorGuiKit.Hint("映射文件每行「资源路径=寻址键」，空行与 # 开头的行忽略。");
            }

            m_IgnoreText[group] = EditListField("忽略规则", m_IgnoreText, group, group.IgnorePatterns, out string[] ignore);
            group.IgnorePatterns = ignore;
            m_TagsText[group] = EditListField("标签", m_TagsText, group, group.Tags, out string[] tags);
            group.Tags = tags;
            EditorGuiKit.Hint("忽略规则与标签都是逗号分隔的列表；忽略规则命中资源文件的文件名或完整路径。");

            if (EditorGUI.EndChangeCheck() && m_Config != null)
            {
                EditorUtility.SetDirty(m_Config);
            }
        }

        private void DrawActions(CollectorConfig config, CollectorPackage package)
        {
            EditorGuiKit.Section("操作");
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(package == null))
                {
                    if (GUILayout.Button("添加收集组"))
                    {
                        config.AddGroup(package, "group" + (package.Groups.Count + 1));
                        EnsureExpanded(package.Groups.Count);
                        m_Expanded[m_Expanded.Count - 1] = true;
                        MarkDirty(config, "已添加收集组");
                    }
                }

                if (GUILayout.Button("保存"))
                {
                    Save(config);
                }

                if (GUILayout.Button("收集预览"))
                {
                    Preview(config, package);
                }

                if (GUILayout.Button("设为构建配置"))
                {
                    AssignToBuildSettings(config);
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("自检修复"))
                {
                    RepairConfig(config);
                }

                if (GUILayout.Button("导出…"))
                {
                    ExportConfig(config);
                }

                if (GUILayout.Button("导入…"))
                {
                    ImportConfig();
                }
            }

            BuildSettings settings = BuildSettingsUtility.Find();
            if (settings != null && settings.CollectorConfig != null)
            {
                EditorGuiKit.Hint("当前构建配置: " + settings.CollectorConfig.name);
            }
        }

        /// <summary>自检并修复确定错误（重名、越界枚举值等），改动只写内存，需点「保存」才落盘。</summary>
        private void RepairConfig(CollectorConfig config)
        {
            List<CollectorConfigFile.Issue> issues = CollectorConfigFile.Repair(config);
            if (issues.Count == 0)
            {
                m_Status = "自检通过：没有发现确定错误";
                return;
            }

            int fixedCount = 0;
            for (int i = 0; i < issues.Count; i++)
            {
                if (issues[i].Fixed)
                {
                    fixedCount++;
                }

                m_Status += (m_Status.Length > 0 ? "\n" : string.Empty) + issues[i].Location + ": " + issues[i].Message;
            }

            m_Status = "自检发现 " + issues.Count + " 项，已自动修复 " + fixedCount + " 项（需手动保存）\n" + m_Status;
            EditorUtility.SetDirty(config);
        }

        private void ExportConfig(CollectorConfig config)
        {
            string path = EditorUtility.SaveFilePanel(
                "导出收集配置", BuildPaths.ProjectRoot, config.name + ".collector.json", "json");
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            try
            {
                File.WriteAllText(path, CollectorConfigFile.Export(config));
                m_Status = "已导出 " + path;
            }
            catch (Exception exception)
            {
                m_Status = "导出失败: " + exception.Message;
            }
        }

        private void ImportConfig()
        {
            string path = EditorUtility.OpenFilePanel("导入收集配置", BuildPaths.ProjectRoot, "json");
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            CollectorConfig imported = CollectorConfigFile.Import(File.ReadAllText(path), out string error);
            if (imported == null)
            {
                m_Status = "导入失败: " + error;
                return;
            }

            string assetPath = AssetDatabase.GenerateUniqueAssetPath(
                "Assets/ImportedCollectorConfig.asset");
            AssetDatabase.CreateAsset(imported, assetPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            m_Config = imported;
            m_Preview = null;
            RefreshConfigs();
            m_Status = "已导入 " + assetPath;
            EditorGUIUtility.PingObject(imported);
        }

        /// <summary>
        /// 收集预览：顶层是包列表，选中一个包就展开它的资源级明细。
        /// 只给「N 个包 / M 个资源」的计数无法定位问题，所以每个资源都能看到寻址键、
        /// 依赖数、标签与共享情况；列表按可视区渲染，行数再多也不截断。
        /// </summary>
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
                DrawPreviewFailures();
                return;
            }

            EditorGUILayout.LabelField(
                "资源 " + m_Preview.Assets.Count
                + " / 包 " + m_Preview.Bundles.Count
                + " / 范围外依赖 " + m_Preview.OutOfScopeAssets.Count
                + " / 共享资源 " + m_Preview.SharedAssets.Count);

            using (new EditorGUILayout.HorizontalScope())
            {
                m_PreviewSearch = EditorGUILayout.TextField("筛选", m_PreviewSearch ?? string.Empty);
                if (GUILayout.Button("清空", GUILayout.Width(48f)))
                {
                    m_PreviewSearch = string.Empty;
                }
            }

            RebuildPreviewFilter();

            EditorGUILayout.LabelField(
                "包（" + m_PreviewModel.VisibleBundles.Count + "/" + m_Preview.Bundles.Count + "）", EditorStyles.miniBoldLabel);
            m_PreviewBundleList.Draw(m_PreviewModel.VisibleBundles.Count, DrawPreviewBundleRow);
            if (m_PreviewModel.VisibleBundles.Count == 0)
            {
                EditorGuiKit.Hint("没有匹配的包。");
                return;
            }

            CollectedBundle selected = m_PreviewModel.SelectedBundle;
            EditorGUILayout.LabelField(
                "资源明细：" + selected.BundleName + "（" + m_PreviewModel.VisibleAssets.Count + "）", EditorStyles.miniBoldLabel);
            DrawPreviewAssetHeader();
            m_PreviewAssetList.Draw(m_PreviewModel.VisibleAssets.Count, DrawPreviewAssetRow);
        }

        private void DrawPreviewBundleRow(int index, Rect row)
        {
            int bundleIndex = m_PreviewModel.VisibleBundles[index];
            CollectedBundle bundle = m_Preview.Bundles[bundleIndex];
            string tags = bundle.Tags.Length > 0 ? "  [" + string.Join(",", bundle.Tags) + "]" : string.Empty;
            string label = bundle.BundleName + "（" + bundle.AssetPaths.Count + " 个资源）" + tags;
            bool selected = index == m_PreviewModel.VisibleBundleIndex;
            if (selected)
            {
                EditorGUI.DrawRect(row, new Color(0.24f, 0.49f, 0.9f, 0.28f));
            }

            if (GUI.Button(row, label, EditorStyles.label))
            {
                m_PreviewModel.SelectVisibleBundle(index);
                m_PreviewAssetList.ResetScroll();
            }
        }

        private void DrawPreviewAssetHeader()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("工程路径", EditorStyles.miniBoldLabel, GUILayout.Width(240f));
                EditorGUILayout.LabelField("寻址键", EditorStyles.miniBoldLabel, GUILayout.Width(180f));
                EditorGUILayout.LabelField("依赖", EditorStyles.miniBoldLabel, GUILayout.Width(40f));
                EditorGUILayout.LabelField("标签 / 共享", EditorStyles.miniBoldLabel);
            }
        }

        private void DrawPreviewAssetRow(int index, Rect row)
        {
            string path = m_PreviewModel.VisibleAssets[index];
            m_Preview.AddressByPath.TryGetValue(path, out string address);
            int dependencies = m_Preview.DependenciesByPath.TryGetValue(path, out string[] deps) && deps != null
                ? deps.Length
                : 0;
            m_Preview.TagsByPath.TryGetValue(path, out string[] tags);
            bool shared = m_Preview.SharedAssets.Contains(path);
            string flags = (tags != null && tags.Length > 0 ? string.Join(",", tags) : string.Empty)
                + (shared ? " 共享" : string.Empty);

            VirtualListState.DrawRow(
                row,
                new[] { path, address ?? string.Empty, dependencies.ToString(), flags },
                new[] { 240f, 180f, 40f });
        }

        /// <summary>收集失败时也要看到「哪些资源参与了循环」「哪些地址撞了」，否则错误信息只有一句话。</summary>
        private void DrawPreviewFailures()
        {
            if (m_Preview.CyclicAssets.Count > 0)
            {
                EditorGUILayout.LabelField("循环依赖参与资源", EditorStyles.miniBoldLabel);
                for (int i = 0; i < m_Preview.CyclicAssets.Count; i++)
                {
                    EditorGUILayout.LabelField("  " + m_Preview.CyclicAssets[i], EditorStyles.miniLabel);
                }
            }

            if (m_Preview.ConflictingAddresses.Count > 0)
            {
                EditorGUILayout.LabelField("地址冲突", EditorStyles.miniBoldLabel);
                for (int i = 0; i < m_Preview.ConflictingAddresses.Count; i++)
                {
                    EditorGUILayout.LabelField("  " + m_Preview.ConflictingAddresses[i], EditorStyles.miniLabel);
                }
            }
        }

        private void RebuildPreviewFilter()
        {
            m_PreviewModel.SetFilter(m_PreviewSearch);
        }

        private void RefreshConfigs()
        {
            m_Configs.Clear();
            string[] guids = AssetDatabase.FindAssets("t:" + nameof(CollectorConfig));
            var paths = new List<string>(guids.Length);
            for (int i = 0; i < guids.Length; i++)
            {
                paths.Add(AssetDatabase.GUIDToAssetPath(guids[i]));
            }

            paths.Sort(StringComparer.Ordinal);
            for (int i = 0; i < paths.Count; i++)
            {
                var config = AssetDatabase.LoadAssetAtPath<CollectorConfig>(paths[i]);
                if (config != null)
                {
                    m_Configs.Add(config);
                }
            }

            if (m_Config == null || !m_Configs.Contains(m_Config))
            {
                m_Config = m_Configs.Count > 0 ? m_Configs[0] : null;
            }
        }

        /// <summary>预览状态里写明本次用的选项来源：没有构建设置资产时就是默认值。</summary>
        private static string DescribeOptions(BuildSettings settings)
        {
            if (settings == null)
            {
                return "，工程内无构建设置资产，用默认值";
            }

            return "，共享资源独立成包 " + (settings.PackSharedAssetsAlone ? "开" : "关")
                + "，依赖缓存 " + (settings.UseAssetDependencyDB ? "开" : "关");
        }

        private void CreateConfig()
        {
            string path = AssetDatabase.GenerateUniqueAssetPath("Assets/NextAssetCollectorConfig.asset");
            var config = CreateInstance<CollectorConfig>();
            AssetDatabase.CreateAsset(config, path);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            m_Config = config;
            RefreshConfigs();
            m_Status = "已创建 " + path;
            EditorGUIUtility.PingObject(config);
        }

        private void Save(CollectorConfig config)
        {
            EditorUtility.SetDirty(config);
            AssetDatabase.SaveAssets();
            m_Status = "已保存 " + AssetDatabase.GetAssetPath(config);
        }

        private void Preview(CollectorConfig config, CollectorPackage package)
        {
            try
            {
                // 与构建同源取上下文：预览漏掉路径校验、共享资源独立成包或依赖缓存，
                // 就会给出与真实构建不同的包划分。
                BuildSettings settings = BuildSettingsUtility.Find();
                CollectorContext context = CollectorContextFactory.Create(settings, out _);
                m_Preview = CollectorRunner.Run(config, context, package != null ? package.Name : null);
                m_PreviewModel.Bind(m_Preview.Success ? m_Preview : null);
                m_PreviewSearch = string.Empty;
                m_Status = m_Preview.Success
                    ? "收集预览（选项同构建" + DescribeOptions(settings) + "）: "
                        + m_Preview.Bundles.Count + " 个包 / " + m_Preview.Assets.Count + " 个资源"
                    : "收集失败: " + m_Preview.ErrorMessage;
            }
            catch (Exception exception)
            {
                m_Preview = null;
                m_Status = "收集预览异常: " + exception.Message;
            }
        }

        private void AssignToBuildSettings(CollectorConfig config)
        {
            BuildSettings settings = BuildSettingsUtility.FindOrCreate();
            settings.CollectorConfig = config;
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            m_Status = "已把 " + config.name + " 设为构建配置";
        }

        private void MarkDirty(CollectorConfig config, string status)
        {
            EditorUtility.SetDirty(config);
            m_Status = status;
        }

        /// <summary>只更新状态行：变更与撤销记录已由 <see cref="CollectorConfigEdit"/> 处理。</summary>
        private void MarkStatus(string status)
        {
            m_Status = status;
        }

        private static string EditListField(
            string label,
            Dictionary<CollectGroup, string> cache,
            CollectGroup group,
            string[] values,
            out string[] parsed)
        {
            if (!cache.TryGetValue(group, out string text))
            {
                text = EditorGuiKit.JoinList(values);
                cache[group] = text;
            }

            string updated = EditorGUILayout.TextField(label, text);
            if (!string.Equals(updated, text, StringComparison.Ordinal))
            {
                text = updated;
                cache[group] = text;
                parsed = EditorGuiKit.ParseList(text);
            }
            else
            {
                parsed = values ?? Array.Empty<string>();
            }

            return text;
        }

        private void EnsureExpanded(int count)
        {
            while (m_Expanded.Count < count)
            {
                m_Expanded.Add(true);
            }

            if (m_Expanded.Count > count)
            {
                m_Expanded.RemoveRange(count, m_Expanded.Count - count);
            }
        }
    }
}