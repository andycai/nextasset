using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using NextAsset.Utility;
using UnityEditor;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 真机构建管线：收集 → 清理 → 整批打包 → 清单/版本/哈希 → 冗余与预算报告 → 首包拷贝。
    /// 任一阶段失败即短路，且失败时不再写后续产物；收集失败时保留上一次构建输出。
    /// </summary>
    public sealed class AssetBundleBuildPipeline : IBuildPipeline
    {
        public string Name => BuildPipelineCatalog.AssetBundleName;

        public BuildResult Run(BuildParameters parameters, IBuildProgress progress)
        {
            if (parameters == null)
            {
                throw new ArgumentNullException(nameof(parameters));
            }

            var result = new BuildResult { OutputDirectory = parameters.OutputDirectory ?? string.Empty };

            progress?.Stage("收集", "收集资源与依赖闭包");
            var watch = Stopwatch.StartNew();
            CollectResult collect = CollectorRunner.Run(parameters.Config, parameters.Context);
            watch.Stop();
            result.Collect = collect;
            result.AddStage(
                "收集",
                watch,
                collect.Success
                    ? collect.Bundles.Count + " 个包 / " + collect.Assets.Count + " 个资源"
                    : collect.ErrorMessage);
            if (!collect.Success)
            {
                return BuildResult.Fail("收集失败: " + collect.ErrorMessage, result);
            }

            if (string.IsNullOrEmpty(parameters.OutputDirectory))
            {
                return BuildResult.Fail("输出目录为空", result);
            }

            // 收集成功后才清空旧产物：收集失败时必须保留上一次可用的构建。
            progress?.Stage("清理", "清空上一次构建输出");
            watch = Stopwatch.StartNew();
            if (parameters.CleanOutput)
            {
                BuildPaths.DeleteDirectory(parameters.OutputDirectory);
            }

            Directory.CreateDirectory(parameters.OutputDirectory);
            watch.Stop();
            result.AddStage("清理", watch, BuildPaths.ToProjectRelative(parameters.OutputDirectory));

            progress?.Stage("打包", "构建 AssetBundle");
            watch = Stopwatch.StartNew();
            BuildOutput build = new BuildPipelineRunner().Run(
                collect,
                parameters.OutputDirectory,
                new AssetBundlePayloadWriter(parameters.BuildTarget, parameters.Compression));
            watch.Stop();
            result.AddStage("打包", watch, build.Success ? build.Bundles.Count + " 个包体" : build.ErrorMessage);
            if (!build.Success)
            {
                return BuildResult.Fail("打包失败: " + build.ErrorMessage, result);
            }

            result.Bundles.AddRange(build.Bundles);

            progress?.Stage("清单", "写出清单、版本记录与包哈希");
            watch = Stopwatch.StartNew();
            ManifestWriter.WriteRuntimeArtifacts(
                collect, build, parameters.OutputDirectory, parameters.PackageName, parameters.PackageVersion);
            result.ManifestPath = Path.Combine(parameters.OutputDirectory, ManifestWriter.ManifestFileName);
            result.SimulateManifestPath = Path.Combine(parameters.OutputDirectory, ManifestWriter.SimulateManifestFileName);
            watch.Stop();
            result.AddStage("清单", watch, ManifestWriter.ManifestFileName + " / " + ManifestWriter.VersionFileName + " / *.hash");

            progress?.Stage("报告", "生成冗余与关键资源体积报告");
            watch = Stopwatch.StartNew();
            var logger = new NextLogger("Build", ELogLevel.Info);
            RedundancyReport redundancy = RedundancyReporter.Generate(collect);
            redundancy.Write(Path.Combine(parameters.OutputDirectory, BuildPipelineRunner.RedundancyReportFileName));
            CriticalBudgetReport budget = CriticalBudgetReporter.Analyze(
                collect, parameters.Config, parameters.Context != null ? parameters.Context.Source : null, logger);
            budget.Write(Path.Combine(parameters.OutputDirectory, BuildPipelineRunner.CriticalBudgetReportFileName));
            watch.Stop();
            result.AddStage("报告", watch, "冗余 " + redundancy.Entries.Count + " 条 / 关键资源占比 " + budget.Ratio.ToString("0.###"));

            // 回读磁盘上的清单：报告窗口与后续步骤都以真实产物为准，而不是内存中的预期。
            if (!ManifestDeserializer.TryRead(
                    File.ReadAllBytes(result.ManifestPath),
                    ManifestReadOptions.Default,
                    out PackageManifest manifest,
                    out string manifestError))
            {
                return BuildResult.Fail("清单回读失败: " + manifestError, result);
            }

            result.Manifest = manifest;

            if (parameters.CopyToStreamingAssets)
            {
                progress?.Stage("首包拷贝", "拷贝运行期产物到内置只读根");
                watch = Stopwatch.StartNew();
                var bundleNames = new List<string>(result.Bundles.Count);
                for (int i = 0; i < result.Bundles.Count; i++)
                {
                    bundleNames.Add(result.Bundles[i].BundleName);
                }

                result.StreamingAssetsDirectory = BuildPaths.GetStreamingAssetsDirectory(parameters.PackageName);
                if (string.Equals(
                        Path.GetFullPath(parameters.OutputDirectory).TrimEnd(Path.DirectorySeparatorChar),
                        Path.GetFullPath(result.StreamingAssetsDirectory).TrimEnd(Path.DirectorySeparatorChar),
                        StringComparison.OrdinalIgnoreCase))
                {
                    watch.Stop();
                    result.AddStage("首包拷贝", watch, "输出目录即内置目录，无需拷贝");
                }
                else
                {
                    IReadOnlyList<string> copied = BuildPaths.CopyRuntimeArtifacts(
                        parameters.OutputDirectory, result.StreamingAssetsDirectory, bundleNames);
                    watch.Stop();
                    result.AddStage(
                        "首包拷贝",
                        watch,
                        BuildPaths.ToProjectRelative(result.StreamingAssetsDirectory) + "（" + copied.Count + " 个文件）");
                }
            }

            result.Success = true;
            return result;
        }
    }
}
