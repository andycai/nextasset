using System.Collections.Generic;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 构建管线清单：显式注册，不做反射发现；新增管线必须同时出现在这里，避免出现「窗口里选不到」。
    /// </summary>
    public static class BuildPipelineCatalog
    {
        public const string AssetBundleName = "AssetBundle";
        public const string ScriptableBundleName = "ScriptableBundle";
        public const string EditorSimulateName = "EditorSimulate";
        public const string DefaultName = AssetBundleName;

        private static readonly string[] s_Names = { AssetBundleName, ScriptableBundleName, EditorSimulateName };

        public static IReadOnlyList<string> Names => s_Names;

        /// <summary>按名称创建管线实例；未知名称返回 null。</summary>
        public static IBuildPipeline Create(string name)
        {
            switch (name)
            {
                case AssetBundleName:
                    return new AssetBundleBuildPipeline();
                case ScriptableBundleName:
                    return new AssetBundleBuildPipeline(ScriptableBundleName, CreateScriptableBundleWriter);
                case EditorSimulateName:
                    return new EditorSimulateBuildPipeline();
                default:
                    return null;
            }
        }

        /// <summary>可脚本化构建管线的写出口：同一套阶段，换引擎实现。</summary>
        private static IBundlePayloadWriter CreateScriptableBundleWriter(BuildParameters parameters)
        {
            return new ScriptableBundlePayloadWriter(
                parameters.BuildTarget,
                parameters.Compression,
                parameters.FileNameStyle,
                parameters.ClearBuildCache,
                parameters.BundleEncryptor);
        }
    }
}
