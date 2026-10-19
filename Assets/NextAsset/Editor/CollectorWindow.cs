using System;
using System.Collections.Generic;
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
        private Vector2 m_Scroll;
        private CollectorConfig m_Config;
        private CollectResult m_Preview;
        private string m_Status = string.Empty;

        private void OnEnable()
        {
            RefreshConfigs();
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

            DrawGroups(m_Config);
            DrawActions(m_Config);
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

        private void DrawGroups(CollectorConfig config)
        {
            IReadOnlyList<CollectGroup> groups = config.Groups;
            EnsureExpanded(groups.Count);
            EditorGuiKit.Section("收集组（" + groups.Count + "）");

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
            group.AddressRule = (EAddressRule)EditorGUILayout.EnumPopup("寻址规则", group.AddressRule);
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

        private void DrawActions(CollectorConfig config)
        {
            EditorGuiKit.Section("操作");
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("添加收集组"))
                {
                    config.AddGroup("group" + (config.Groups.Count + 1));
                    EnsureExpanded(config.Groups.Count);
                    m_Expanded[m_Expanded.Count - 1] = true;
                    MarkDirty(config, "已添加收集组");
                }

                if (GUILayout.Button("保存"))
                {
                    Save(config);
                }

                if (GUILayout.Button("收集预览"))
                {
                    Preview(config);
                }

                if (GUILayout.Button("设为构建配置"))
                {
                    AssignToBuildSettings(config);
                }
            }

            BuildSettings settings = BuildSettingsUtility.Find();
            if (settings != null && settings.CollectorConfig != null)
            {
                EditorGuiKit.Hint("当前构建配置: " + settings.CollectorConfig.name);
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
                + " / 范围外依赖 " + m_Preview.OutOfScopeAssets.Count);
            int shown = Mathf.Min(m_Preview.Bundles.Count, 60);
            for (int i = 0; i < shown; i++)
            {
                CollectedBundle bundle = m_Preview.Bundles[i];
                EditorGUILayout.LabelField(
                    "  " + bundle.BundleName + "（" + bundle.AssetPaths.Count + " 个资源）", EditorStyles.miniLabel);
            }

            if (m_Preview.Bundles.Count > shown)
            {
                EditorGuiKit.Hint("… 另有 " + (m_Preview.Bundles.Count - shown) + " 个包未显示");
            }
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

        private void Preview(CollectorConfig config)
        {
            try
            {
                var context = new CollectorContext
                {
                    Source = new AssetDatabaseCollectorSource(BuildPaths.ProjectRoot),
                    MappingFileLoader = path => CollectorMappingFile.Load(BuildPaths.ProjectRoot, path),
                };
                m_Preview = CollectorRunner.Run(config, context);
                m_Status = m_Preview.Success
                    ? "收集预览: " + m_Preview.Bundles.Count + " 个包 / " + m_Preview.Assets.Count + " 个资源"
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
