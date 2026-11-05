using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor
{
    /// <summary>
    /// AssetBundle 资产的自定义 Inspector：列出包内资源路径与包体大小。
    /// 构建后想知道「这个包里到底装了什么」原先只能靠清单 JSON 或报告窗口反查；
    /// 选中 <c>.bundle</c>（构建中间目录里的产物）就能直接看到。
    /// </summary>
    [CustomEditor(typeof(AssetBundle))]
    internal sealed class AssetBundleInspector : UnityEditor.Editor
    {
        private bool m_Advanced;

        public override void OnInspectorGUI()
        {
            var bundle = target as AssetBundle;
            if (bundle == null)
            {
                return;
            }

            using (new EditorGUI.DisabledScope(true))
            {
                var left = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperLeft };
                GUILayout.Label(new GUIContent("包名: " + bundle.name), left);

                string[] assets = bundle.GetAllAssetNames();
                EditorGUILayout.LabelField("资源数", assets.Length.ToString());
                for (int i = 0; i < assets.Length; i++)
                {
                    EditorGUILayout.LabelField(assets[i], EditorStyles.miniLabel);
                }

                m_Advanced = EditorGUILayout.Foldout(m_Advanced, "高级数据");
            }

            if (m_Advanced)
            {
                EditorGUI.indentLevel++;
                base.OnInspectorGUI();
                EditorGUI.indentLevel--;
            }
        }
    }
}
