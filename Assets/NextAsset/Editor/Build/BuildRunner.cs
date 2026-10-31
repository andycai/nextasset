using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Manifest;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 构建入口：校验参数、选择管线、执行构建并写出构建报告。
    /// 清理与产物写入由管线自己负责，报告写出放在这里，保证模拟构建与真机构建都能产出可回放的结论。
    /// </summary>
    public static class BuildRunner
    {
        public static BuildResult Run(BuildParameters parameters, string pipelineName, IBuildProgress progress = null)
        {
            if (parameters == null)
            {
                return BuildResult.Fail("构建参数为空");
            }

            if (parameters.Config == null)
            {
                return BuildResult.Fail("未选择收集配置（CollectorConfig）");
            }

            if (parameters.Context == null || parameters.Context.Source == null)
            {
                return BuildResult.Fail("缺少收集资源来源");
            }

            if (string.IsNullOrEmpty(parameters.PackageName))
            {
                return BuildResult.Fail("包名不得为空");
            }

            IBuildPipeline pipeline = BuildPipelineCatalog.Create(pipelineName);
            if (pipeline == null)
            {
                return BuildResult.Fail("未知构建管线: " + pipelineName);
            }

            try
            {
                BuildResult result = pipeline.Run(parameters, progress);
                if (result == null)
                {
                    return BuildResult.Fail("构建管线未返回结论");
                }

                if (!result.Success)
                {
                    return result;
                }

                BuildPaths.ValidateSegment(parameters.PackageName);
                BuildPaths.ValidateSegment(parameters.PackageVersion);
                result.Report = BuildReport.Create(parameters, pipelineName, result);
                if (!string.IsNullOrEmpty(result.OutputDirectory) && Directory.Exists(result.OutputDirectory))
                {
                    BuildPaths.RequireManagedPath(result.OutputDirectory);
                    result.ReportPath = Path.Combine(
                        result.OutputDirectory,
                        PackageFileNaming.GetBuildReportFileName(parameters.PackageName, parameters.PackageVersion));
                    BuildReport.Write(result.ReportPath, result.Report);
                }

                // 依赖缓存只影响下次收集速度：构建成功后统一落盘，失败时不写半份缓存。
                parameters.DependencyDatabase?.Save();

                progress?.Progress(1f, "构建完成");
                return result;
            }
            catch (Exception exception)
            {
                return BuildResult.Fail("构建异常: " + exception.Message);
            }
        }

        /// <summary>清理包根目录（含中间产物与全部版本）、内置只读根与模拟清单缓存；返回被删除的工程相对路径。</summary>
        public static List<string> Clean(BuildParameters parameters)
        {
            var removed = new List<string>();
            if (parameters == null || string.IsNullOrEmpty(parameters.PackageName))
            {
                return removed;
            }

            BuildPaths.ValidateSegment(parameters.PackageName);
            if (!string.IsNullOrEmpty(parameters.OutputDirectory)
                && Directory.Exists(parameters.OutputDirectory)
                && BuildPaths.IsSafeToClean(parameters.OutputDirectory))
            {
                BuildPaths.DeleteDirectory(parameters.OutputDirectory);
                removed.Add(DisplayPath(parameters.OutputDirectory));
            }

            string streamingDirectory = BuildPaths.GetStreamingAssetsDirectory(parameters.PackageName);
            if (Directory.Exists(streamingDirectory) && BuildPaths.IsSafeToClean(streamingDirectory))
            {
                BuildPaths.DeleteDirectory(streamingDirectory);
                removed.Add(DisplayPath(streamingDirectory));
            }

            string cacheDirectory = string.IsNullOrEmpty(parameters.SimulateCacheDirectory)
                ? BuildPaths.GetSimulateCacheDirectory()
                : parameters.SimulateCacheDirectory;
            string cacheFile = Path.Combine(cacheDirectory, NextAsset.EditorBridge.SimulateManifestCacheFormat.GetFileName(parameters.PackageName));
            BuildPaths.RequireManagedPath(cacheFile);
            if (File.Exists(cacheFile))
            {
                File.Delete(cacheFile);
                removed.Add(DisplayPath(cacheFile));
            }

            return removed;
        }

        /// <summary>日志展示用路径：工程内用相对路径，工程外用绝对路径。</summary>
        private static string DisplayPath(string path)
        {
            string relative = BuildPaths.ToProjectRelative(path);
            return relative.Length > 0 ? relative : path;
        }
    }
}