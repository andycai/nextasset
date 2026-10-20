using System;
using System.Diagnostics;
using System.IO;
using NextAsset.Editor.Collector;
using NextAsset.Editor.Simulate;
using NextAsset.EditorBridge;
using NextAsset.Manifest;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 编辑器模拟管线：收集 → 生成编辑器模拟清单 → 写入时间戳缓存；不产生也不读取任何包体文件。
    /// 缓存命中时直接复用上一次模拟清单，资源时间戳变化后才重建。
    /// </summary>
    public sealed class EditorSimulateBuildPipeline : IBuildPipeline
    {
        public string Name => BuildPipelineCatalog.EditorSimulateName;

        public BuildResult Run(BuildParameters parameters, IBuildProgress progress)
        {
            if (parameters == null)
            {
                throw new ArgumentNullException(nameof(parameters));
            }

            var result = new BuildResult();

            progress?.Stage("收集", "收集资源与依赖闭包");
            var watch = Stopwatch.StartNew();
            CollectResult collect = CollectorRunner.Run(parameters.Config, parameters.Context, parameters.PackageName);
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

            progress?.Stage("模拟清单", "生成编辑器模拟清单并写入时间戳缓存");
            watch = Stopwatch.StartNew();
            string cacheDirectory = string.IsNullOrEmpty(parameters.SimulateCacheDirectory)
                ? BuildPaths.GetSimulateCacheDirectory()
                : parameters.SimulateCacheDirectory;

            PackageManifest manifest = ManifestWriter.BuildEditorSimulationManifest(
                collect, parameters.PackageName, parameters.PackageVersion, parameters.FileNameStyle);
            SimulateManifest simulate = ManifestWriter.BuildSimulateManifest(collect, manifest);
            byte[] bytes = SimulateManifestSerializer.ToBytes(simulate);
            ICollectorAssetSource source = parameters.Context.Source;
            Func<string, long> timestamps = path => source.GetLastWriteTimeUtcTicks(path);

            byte[] cached = SimulateManifestCache.GetOrBuild(
                cacheDirectory,
                parameters.PackageName,
                collect.Assets,
                timestamps,
                () => bytes,
                out bool rebuilt,
                out double elapsedSeconds);
            if (!SimulateManifestSerializer.TryFromBytes(cached, out SimulateManifest cachedManifest, out string error))
            {
                return BuildResult.Fail("模拟清单缓存解析失败: " + error, result);
            }

            result.SimulateManifest = cachedManifest;
            result.Manifest = cachedManifest.BaseManifest;
            result.SimulateManifestPath = Path.Combine(
                cacheDirectory, SimulateManifestCacheFormat.GetFileName(parameters.PackageName));
            watch.Stop();
            result.AddStage(
                "模拟清单",
                watch,
                (rebuilt ? "已重建" : "命中缓存") + "，生成耗时 " + elapsedSeconds.ToString("0.###") + "s");

            result.Success = true;
            return result;
        }
    }
}
