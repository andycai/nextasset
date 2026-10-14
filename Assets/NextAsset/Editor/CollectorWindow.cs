using System.Collections.Generic;
using NextAsset.Editor.Collector;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor
{
    /// <summary>收集配置审阅窗口：列出全部收集组及其规则，并提供构建与重建模拟清单入口。</summary>
    public sealed class CollectorWindow : EditorWindow
    {
        private Vector2 m_Scroll;

        [MenuItem("NextAsset/Collector Window")]
        public static void Open()
        {
            GetWindow<CollectorWindow>("NextAsset Collector");
        }

        private void OnGUI()
        {
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            var configs = new List<CollectorConfig>();
            string[] guids = AssetDatabase.FindAssets("t:CollectorConfig");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var config = AssetDatabase.LoadAssetAtPath<CollectorConfig>(path);
                if (config != null)
                {
                    configs.Add(config);
                }
            }

            if (configs.Count == 0)
            {
                EditorGUILayout.HelpBox("未找到 CollectorConfig 资产", MessageType.Info);
            }

            for (int c = 0; c < configs.Count; c++)
            {
                CollectorConfig config = configs[c];
                EditorGUILayout.LabelField(config.name, EditorStyles.boldLabel);
                IReadOnlyList<CollectGroup> groups = config.Groups;
                for (int g = 0; g < groups.Count; g++)
                {
                    CollectGroup group = groups[g];
                    EditorGUILayout.LabelField(
                        "  " + group.Name,
                        (group.Enabled ? "启用" : "停用") + " | " + group.CollectPath + " | " + group.PackStrategy + " | " + group.AddressRule);
                }

                if (GUILayout.Button("重建模拟清单"))
                {
                    RebuildSimulateManifest(config);
                }
            }

            EditorGUILayout.EndScrollView();
        }

        private static void RebuildSimulateManifest(CollectorConfig config)
        {
            try
            {
                var context = new CollectorContext
                {
                    Source = new AssetDatabaseCollectorSource(System.IO.Directory.GetCurrentDirectory()),
                };
                CollectResult result = CollectorRunner.Run(config, context);
                if (!result.Success)
                {
                    Debug.LogError("[NextAsset] 收集失败: " + result.ErrorMessage);
                    return;
                }

                Debug.Log("[NextAsset] 收集成功，包数 " + result.Bundles.Count);
            }
            catch (System.Exception exception)
            {
                Debug.LogError("[NextAsset] 重建模拟清单失败: " + exception.Message);
            }
        }
    }
}
