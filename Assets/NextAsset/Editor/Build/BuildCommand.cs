using System;
using System.Collections.Generic;
using NextAsset.Editor.Collector;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 批处理构建入口，供 CI 直接调用：
    /// Unity -batchmode -projectPath &lt;工程&gt; -executeMethod NextAsset.Editor.Build.BuildCommand.BuildFromSettings
    ///
    /// 可选命令行覆盖（缺省时使用工程内构建设置资产）：
    /// -nextAssetConfig &lt;CollectorConfig 资产路径&gt;
    /// -nextAssetOutput &lt;输出目录&gt;
    /// -nextAssetPipeline &lt;AssetBundle|EditorSimulate&gt;
    /// -nextAssetNoCopy（不拷贝到内置目录）
    /// 构建失败时以非零退出码结束。
    /// </summary>
    public static class BuildCommand
    {
        public static void BuildFromSettings()
        {
            BuildSettings settings = BuildSettingsUtility.Find();
            if (settings == null)
            {
                // 无设置资产时允许完全由命令行驱动：用内存实例，不往工程里写资产。
                if (string.IsNullOrEmpty(ReadArgument(Environment.GetCommandLineArgs(), "-nextAssetConfig")))
                {
                    Fail("未找到构建设置资产 " + BuildSettingsUtility.DefaultAssetPath
                        + "，且命令行未提供 -nextAssetConfig");
                    return;
                }

                settings = ScriptableObject.CreateInstance<BuildSettings>();
            }

            if (!TryApplyCommandLineOverrides(settings, out string overrideError))
            {
                Fail(overrideError);
                return;
            }

            BuildResult result = BuildRunner.Run(settings.CreateParameters(), settings.PipelineName);
            if (!result.Success)
            {
                Fail(result.ErrorMessage);
                return;
            }

            string location = !string.IsNullOrEmpty(result.OutputDirectory)
                ? DisplayPath(result.OutputDirectory)
                : DisplayPath(result.SimulateManifestPath);
            string report = string.IsNullOrEmpty(result.ReportPath)
                ? "（模拟构建不产出报告）"
                : DisplayPath(result.ReportPath);
            Debug.Log(
                "[NextAsset] 构建成功: " + location
                + " / " + result.Bundles.Count + " 个包体 / 报告 " + report);
            Exit(0);
        }

        private static bool TryApplyCommandLineOverrides(BuildSettings settings, out string error)
        {
            error = string.Empty;
            string[] args = Environment.GetCommandLineArgs();

            string configPath = ReadArgument(args, "-nextAssetConfig");
            if (!string.IsNullOrEmpty(configPath))
            {
                var config = AssetDatabase.LoadAssetAtPath<CollectorConfig>(configPath);
                if (config == null)
                {
                    error = "命令行指定的收集配置不存在: " + configPath;
                    return false;
                }

                settings.CollectorConfig = config;
            }

            string output = ReadArgument(args, "-nextAssetOutput");
            if (!string.IsNullOrEmpty(output))
            {
                settings.OutputDirectory = output;
            }

            string pipeline = ReadArgument(args, "-nextAssetPipeline");
            if (!string.IsNullOrEmpty(pipeline))
            {
                if (!ContainsPipeline(pipeline))
                {
                    error = "命令行指定的构建管线未知: " + pipeline;
                    return false;
                }

                settings.PipelineName = pipeline;
            }

            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "-nextAssetNoCopy", StringComparison.Ordinal))
                {
                    settings.CopyToStreamingAssets = false;
                }
            }

            return true;
        }

        private static string ReadArgument(string[] args, string name)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.Ordinal))
                {
                    return args[i + 1];
                }
            }

            return null;
        }

        private static bool ContainsPipeline(string name)
        {
            IReadOnlyList<string> names = BuildPipelineCatalog.Names;
            for (int i = 0; i < names.Count; i++)
            {
                if (string.Equals(names[i], name, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string DisplayPath(string path)
        {
            string relative = BuildPaths.ToProjectRelative(path);
            return relative.Length > 0 ? relative : path;
        }

        private static void Fail(string message)
        {
            Debug.LogError("[NextAsset] 构建失败: " + message);
            Exit(1);
        }

        private static void Exit(int exitCode)
        {
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(exitCode);
            }
        }
    }
}
