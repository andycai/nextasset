using System.Collections.Generic;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 构建管线清单：显式注册，不做反射发现；新增管线必须同时出现在这里，避免出现「窗口里选不到」。
    /// </summary>
    public static class BuildPipelineCatalog
    {
        public const string AssetBundleName = "AssetBundle";
        public const string EditorSimulateName = "EditorSimulate";
        public const string DefaultName = AssetBundleName;

        private static readonly string[] s_Names = { AssetBundleName, EditorSimulateName };

        public static IReadOnlyList<string> Names => s_Names;

        /// <summary>按名称创建管线实例；未知名称返回 null。</summary>
        public static IBuildPipeline Create(string name)
        {
            switch (name)
            {
                case AssetBundleName:
                    return new AssetBundleBuildPipeline();
                case EditorSimulateName:
                    return new EditorSimulateBuildPipeline();
                default:
                    return null;
            }
        }
    }
}
