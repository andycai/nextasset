using System;
using NextAsset.Editor.Collector;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor.Tools
{
    /// <summary>
    /// 变体收集窗口：选收集包、选输出路径、收集一次、可选把结果纳入收集组。
    /// 不做后台步骤机——收集本身是同步的，按钮返回时结果已经落盘。
    /// </summary>
    public sealed class ShaderVariantCollectorWindow : EditorWindow
    {
        private const string MenuPath = "NextAsset/变体收集";
        private const string PrefKeyPrefix = "NextAsset.ShaderVariantCollector.";

        private CollectorConfig m_Config;
        private int m_PackageIndex;
        private string m_SavePath = "Assets/NextAssetGenerated/ShaderVariants/core.shadervariants";
        private string m_ExtraFolders = string.Empty;
        private ShaderVariantCollectResult m_Result;
        private CollectGroup m_AddedGroup;
        private Vector2 m_Scroll;

        [MenuItem(MenuPath)]
        public static void Open()
        {
            var window = GetWindow<ShaderVariantCollectorWindow>("变体收集");
            window.minSize = new Vector2(480f, 320f);
            window.Show();
        }

        private void OnEnable()
        {
            m_SavePath = EditorPrefs.GetString(PrefKeyPrefix + "SavePath", m_SavePath);
            m_ExtraFolders = EditorPrefs.GetString(PrefKeyPrefix + "ExtraFolders", string.Empty);
            m_Config = FindFirstConfig();
        }

        private void OnGUI()
        {
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            DrawConfig();
            DrawOutput();
            EditorGUILayout.Space();
            DrawActions();
            DrawResult();
            EditorGUILayout.EndScrollView();
        }

        private void DrawConfig()
        {
            EditorGUILayout.LabelField("收集来源", EditorStyles.boldLabel);
            m_Config = (CollectorConfig)EditorGUILayout.ObjectField(
                "收集配置", m_Config, typeof(CollectorConfig), false);

            if (m_Config == null || m_Config.Packages.Count == 0)
            {
                EditorGUILayout.HelpBox("选择一个收集配置；材质将从所选收集包里取。", MessageType.Info);
                return;
            }

            var names = new string[m_Config.Packages.Count];
            for (int i = 0; i < names.Length; i++)
            {
                names[i] = m_Config.Packages[i].Name;
            }

            m_PackageIndex = Mathf.Clamp(m_PackageIndex, 0, names.Length - 1);
            m_PackageIndex = EditorGUILayout.Popup("收集包", m_PackageIndex, names);
        }

        private void DrawOutput()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("输出", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            m_SavePath = EditorGUILayout.TextField("变体集合", m_SavePath);
            if (GUILayout.Button("...", GUILayout.Width(28f)))
            {
                string picked = EditorUtility.SaveFilePanelInProject(
                    "保存变体集合", "shader_variants", "shadervariants", "选择输出路径");
                if (!string.IsNullOrEmpty(picked))
                {
                    m_SavePath = picked;
                }
            }

            EditorGUILayout.EndHorizontal();
            m_ExtraFolders = EditorGUILayout.TextField(
                new GUIContent("额外目录", "分号分隔；目录里的材质也会摆进球阵，可为空"), m_ExtraFolders);
        }

        private void DrawActions()
        {
            using (new EditorGUI.DisabledScope(m_Config == null))
            {
                if (GUILayout.Button("收集变体", GUILayout.Height(28f)))
                {
                    CollectOnce();
                }

                using (new EditorGUI.DisabledScope(m_Result == null || !m_Result.Success))
                {
                    if (GUILayout.Button("纳入收集组", GUILayout.Height(22f)))
                    {
                        AddToCollector();
                    }
                }
            }
        }

        private void DrawResult()
        {
            if (m_Result == null)
            {
                return;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("结果", EditorStyles.boldLabel);
            if (!m_Result.Success)
            {
                EditorGUILayout.HelpBox(m_Result.Error, MessageType.Error);
                return;
            }

            EditorGUILayout.LabelField("材质", m_Result.MaterialCount.ToString());
            EditorGUILayout.LabelField("着色器", m_Result.ShaderCount.ToString());
            EditorGUILayout.LabelField("变体", m_Result.VariantCount.ToString());
            EditorGUILayout.LabelField("文件", m_Result.SavePath);
            if (m_AddedGroup != null)
            {
                EditorGUILayout.HelpBox("已纳入收集组 " + m_AddedGroup.Name + "（" + m_AddedGroup.CollectPath + "）", MessageType.Info);
            }
        }

        private void CollectOnce()
        {
            EditorPrefs.SetString(PrefKeyPrefix + "SavePath", m_SavePath);
            EditorPrefs.SetString(PrefKeyPrefix + "ExtraFolders", m_ExtraFolders);
            m_AddedGroup = null;

            string packageName = SelectedPackageName();
            string[] extraFolders = string.IsNullOrEmpty(m_ExtraFolders)
                ? Array.Empty<string>()
                : m_ExtraFolders.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);

            m_Result = ShaderVariantCollector.Collect(m_Config, packageName, m_SavePath, extraFolders);
            if (m_Result.Success)
            {
                Debug.Log("[NextAsset] 变体收集完成: " + m_Result.SavePath
                    + " 材质=" + m_Result.MaterialCount
                    + " 着色器=" + m_Result.ShaderCount
                    + " 变体=" + m_Result.VariantCount);
            }
            else
            {
                Debug.LogError("[NextAsset] 变体收集失败: " + m_Result.Error);
            }
        }

        private void AddToCollector()
        {
            m_AddedGroup = ShaderVariantCollector.AddToGroup(m_Config, SelectedPackageName(), m_Result.SavePath);
            EditorUtility.SetDirty(m_Config);
            AssetDatabase.SaveAssets();
        }

        private string SelectedPackageName()
        {
            if (m_Config == null || m_Config.Packages.Count == 0)
            {
                return null;
            }

            return m_Config.Packages[Mathf.Clamp(m_PackageIndex, 0, m_Config.Packages.Count - 1)].Name;
        }

        private static CollectorConfig FindFirstConfig()
        {
            string[] guids = AssetDatabase.FindAssets("t:CollectorConfig");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (path.StartsWith("Assets/NextAsset", StringComparison.Ordinal))
                {
                    continue;
                }

                var config = AssetDatabase.LoadAssetAtPath<CollectorConfig>(path);
                if (config != null)
                {
                    return config;
                }
            }

            return null;
        }
    }
}
