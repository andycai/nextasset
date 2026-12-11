using System;
using System.Collections.Generic;
using System.Globalization;
using NextAsset.Editor.Collector;
using NextAsset.Editor.Tools;
using NextAsset.Manifest;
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
    /// -nextAssetPipeline &lt;AssetBundle|ScriptableBundle|EditorSimulate&gt;
    /// -nextAssetNameStyle &lt;BundleName|HashName|BundleName_HashName&gt;
    /// -nextAssetPackage &lt;包名|all&gt;（all 表示依次构建收集配置里的每个包）
    /// -nextAssetCopy &lt;None|ClearAndCopyAll|ClearAndCopyByTags|OnlyCopyAll|OnlyCopyByTags&gt;
    /// -nextAssetCopyTags &lt;分号分隔的标签&gt;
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

            // -nextAssetCompare <旧版本目录>：只对比、不构建，供 CI 在发版前估算下载量。
            string compareDirectory = ReadArgument(Environment.GetCommandLineArgs(), "-nextAssetCompare");
            if (!string.IsNullOrEmpty(compareDirectory))
            {
                CompareAndExit(settings, compareDirectory);
                return;
            }

            string packageArgument = ReadArgument(Environment.GetCommandLineArgs(), "-nextAssetPackage");
            List<string> packages = ResolvePackages(settings, packageArgument);
            if (packages == null)
            {
                Fail("收集配置里没有可构建的包: " + (packageArgument ?? "（未指定）"));
                return;
            }

            // 逐个包构建时资产引用可能被卸载：先握住配置引用，每轮显式传回去。
            CollectorConfig config = settings.CollectorConfig;
            if (config == null)
            {
                Fail("构建设置没有关联收集配置");
                return;
            }

            int succeeded = 0;
            for (int i = 0; i < packages.Count; i++)
            {
                if (config.FindPackage(packages[i]) == null)
                {
                    Fail("收集配置里没有名为 " + packages[i] + " 的收集包");
                    return;
                }

                settings.PackageName = packages[i];
                settings.CollectorConfig = config;
                BuildParameters parameters = settings.CreateParameters();
                parameters.Config = config;
                BuildResult result = BuildRunner.Run(parameters, settings.PipelineName);
                if (!result.Success)
                {
                    Fail("包 " + packages[i] + " 构建失败: " + result.ErrorMessage);
                    return;
                }

                succeeded++;
                string location = !string.IsNullOrEmpty(result.OutputDirectory)
                    ? DisplayPath(result.OutputDirectory)
                    : DisplayPath(result.SimulateManifestPath);
                string report = string.IsNullOrEmpty(result.ReportPath)
                    ? "（模拟构建不产出报告）"
                    : DisplayPath(result.ReportPath);
                Debug.Log(
                    "[NextAsset] 构建成功 [" + packages[i] + "]: " + location
                    + " / " + result.Bundles.Count + " 个包体（"
                    + (result.Report != null ? result.Report.FileNameStyle : "?") + "）"
                    + " / 报告 " + report);

                // 阶段耗时是批处理构建唯一的耗时可见度：总时间对不上时，先看这一段落在哪个阶段。
                double totalSeconds = 0.0;
                for (int s = 0; s < result.Stages.Count; s++)
                {
                    BuildStage stage = result.Stages[s];
                    totalSeconds += stage.Seconds;
                    Debug.Log("[NextAsset] 阶段 " + stage.Name + " "
                        + stage.Seconds.ToString("F2", CultureInfo.InvariantCulture) + "s"
                        + (string.IsNullOrEmpty(stage.Note) ? string.Empty : " / " + stage.Note));
                }

                Debug.Log("[NextAsset] 阶段合计 " + totalSeconds.ToString("F2", CultureInfo.InvariantCulture) + "s");
            }

            Debug.Log("[NextAsset] 全部构建完成: " + succeeded + " 个包");
            Exit(0);
        }

        private static void CompareAndExit(BuildSettings settings, string oldDirectory)
        {
            string newDirectory = ReadArgument(Environment.GetCommandLineArgs(), "-nextAssetOutput");
            if (string.IsNullOrEmpty(newDirectory))
            {
                newDirectory = settings.ResolveOutputDirectory();
            }

            PackageComparisonResult result = PackageComparator.CompareDirectories(
                oldDirectory, newDirectory, settings.PackageName);
            if (!result.Success)
            {
                Fail("补丁包对比失败: " + result.Error);
                return;
            }

            Debug.Log("[NextAsset] 补丁包对比: " + result.Summary());
            for (int i = 0; i < result.Changes.Count; i++)
            {
                BundleChange change = result.Changes[i];
                Debug.Log("[NextAsset] 对比 " + change.Change
                    + " " + change.BundleName
                    + " old=" + change.OldSize
                    + " new=" + change.NewSize);
            }

            Exit(0);
        }

        /// <summary>
        /// 解析要构建的包：未指定时用设置里的包名，all 表示收集配置里的全部启用包。
        /// 返回 null 表示配置里没有可构建的包。
        /// </summary>
        private static List<string> ResolvePackages(BuildSettings settings, string argument)
        {
            if (!string.Equals(argument, "all", StringComparison.OrdinalIgnoreCase))
            {
                return new List<string> { string.IsNullOrEmpty(argument) ? settings.PackageName : argument };
            }

            var names = new List<string>();
            if (settings.CollectorConfig != null)
            {
                IReadOnlyList<CollectorPackage> packages = settings.CollectorConfig.Packages;
                for (int i = 0; i < packages.Count; i++)
                {
                    if (packages[i].Enabled)
                    {
                        names.Add(packages[i].Name);
                    }
                }
            }

            return names.Count > 0 ? names : null;
        }

        private static bool TryApplyCommandLineOverrides(BuildSettings settings, out string error)
        {
            return TryApplyCommandLineOverrides(settings, Environment.GetCommandLineArgs(), out error);
        }

        /// <summary>
        /// 把命令行参数覆盖到设置资产上。单独暴露成可传参的入口，CI 的参数映射才能被测试钉住。
        /// </summary>
        public static bool TryApplyCommandLineOverrides(BuildSettings settings, string[] args, out string error)
        {
            error = string.Empty;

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

            string nameStyle = ReadArgument(args, "-nextAssetNameStyle");
            if (!string.IsNullOrEmpty(nameStyle))
            {
                if (!Enum.TryParse(nameStyle, true, out EFileNameStyle style)
                    || !BundleFileNaming.IsDefined(style))
                {
                    error = "命令行指定的包体命名样式未知: " + nameStyle;
                    return false;
                }

                settings.FileNameStyle = style;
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

            string copy = ReadArgument(args, "-nextAssetCopy");
            if (!string.IsNullOrEmpty(copy))
            {
                if (!Enum.TryParse(copy, true, out EBundledCopyOption copyOption))
                {
                    error = "命令行指定的首包拷贝选项未知: " + copy;
                    return false;
                }

                settings.BundledCopyOption = copyOption;
            }

            string copyTags = ReadArgument(args, "-nextAssetCopyTags");
            if (!string.IsNullOrEmpty(copyTags))
            {
                settings.BundledCopyTags = copyTags;
            }

            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "-nextAssetNoCopy", StringComparison.Ordinal))
                {
                    settings.BundledCopyOption = EBundledCopyOption.None;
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
                // CI 只能看到日志和退出码：把退出码也写进日志，失败原因与码才能对着看。
                Debug.Log("[NextAsset] 退出码: " + exitCode.ToString(CultureInfo.InvariantCulture));
                EditorApplication.Exit(exitCode);
            }
        }
    }
}