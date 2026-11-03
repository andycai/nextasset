using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using NextAsset.Utility;
using UnityEditor;
using UnityEngine.SceneManagement;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 真机构建管线：收集 → 清理 → 整批打包（中间目录）→ 改名搬进交付目录 → 清单/版本/包哈希 → 冗余与预算报告 → 首包拷贝。
    /// 目录结构对齐 YooAsset：`&lt;包根&gt;/OutputCache` 放引擎中间产物，`&lt;包根&gt;/&lt;版本&gt;` 放交付产物。
    /// 任一阶段失败即短路，且失败时不再写后续产物；收集失败时保留上一次构建输出。
    /// 引擎写出口由构造时注入：同一套阶段既能跑内置 AssetBundle 构建，也能跑可脚本化构建管线；测试可注入确定性桩。
    /// </summary>
    public sealed class AssetBundleBuildPipeline : IBuildPipeline
    {
        private readonly string m_Name;
        private readonly Func<BuildParameters, IBundlePayloadWriter> m_WriterFactory;

        public AssetBundleBuildPipeline()
            : this(BuildPipelineCatalog.AssetBundleName, CreateBuiltinAssetBundleWriter)
        {
        }

        public AssetBundleBuildPipeline(string name, Func<BuildParameters, IBundlePayloadWriter> writerFactory)
        {
            m_Name = string.IsNullOrEmpty(name) ? BuildPipelineCatalog.AssetBundleName : name;
            m_WriterFactory = writerFactory ?? CreateBuiltinAssetBundleWriter;
        }

        public string Name => m_Name;

        /// <summary>默认写出口：Unity 内置 <c>BuildPipeline.BuildAssetBundles</c>。</summary>
        private static IBundlePayloadWriter CreateBuiltinAssetBundleWriter(BuildParameters parameters)
        {
            return new AssetBundlePayloadWriter(
                parameters.BuildTarget,
                parameters.Compression,
                parameters.FileNameStyle,
                parameters.ClearBuildCache,
                parameters.BundleEncryptor);
        }

        public BuildResult Run(BuildParameters parameters, IBuildProgress progress)
        {
            if (parameters == null)
            {
                throw new ArgumentNullException(nameof(parameters));
            }

            BuildPaths.ValidateSegment(parameters.PackageName);
            BuildPaths.ValidateSegment(parameters.PackageVersion);
            BuildPaths.RequireManagedPath(parameters.OutputDirectory);
            var result = new BuildResult { PackageRootDirectory = parameters.OutputDirectory ?? string.Empty };

            if (UnityEditor.BuildPipeline.isBuildingPlayer)
            {
                return BuildResult.Fail("正在构建播放器，不能同时构建资源包", result);
            }

            if (parameters.BuildTarget == BuildTarget.NoTarget)
            {
                return BuildResult.Fail("未选择目标平台", result);
            }

            if (HasDirtyScenes())
            {
                return BuildResult.Fail("存在未保存的场景，请先保存后再构建", result);
            }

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

            if (string.IsNullOrEmpty(parameters.OutputDirectory))
            {
                return BuildResult.Fail("输出目录为空", result);
            }

            if (string.IsNullOrEmpty(parameters.PackageVersion))
            {
                return BuildResult.Fail("包版本为空", result);
            }

            string pipelineDirectory = BuildPaths.GetPipelineOutputDirectory(parameters.OutputDirectory);
            string packageDirectory = BuildPaths.GetPackageOutputDirectory(
                parameters.OutputDirectory, parameters.PackageVersion);
            result.OutputDirectory = packageDirectory;

            // 收集成功后才清空旧产物：收集失败时必须保留上一次可用的构建。
            // 清缓存删整个包根（含 OutputCache），否则只删本次交付目录，中间产物留给增量构建复用。
            progress?.Stage("清理", parameters.ClearBuildCache ? "清空包根与构建缓存" : "清空本次交付目录");
            watch = Stopwatch.StartNew();
            if (parameters.ClearBuildCache)
            {
                BuildPaths.DeleteDirectory(parameters.OutputDirectory);
            }
            else if (parameters.CleanOutput)
            {
                BuildPaths.DeleteDirectory(packageDirectory);
            }

            Directory.CreateDirectory(pipelineDirectory);
            Directory.CreateDirectory(packageDirectory);
            watch.Stop();
            result.AddStage("清理", watch, BuildPaths.ToProjectRelative(packageDirectory));

            progress?.Stage("打包", "构建 AssetBundle 到中间目录");
            watch = Stopwatch.StartNew();
            BuildOutput build = new BuildPipelineRunner().Run(
                collect,
                pipelineDirectory,
                m_WriterFactory(parameters));
            watch.Stop();
            result.AddStage("打包", watch, build.Success ? build.Bundles.Count + " 个包体" : build.ErrorMessage);
            if (!build.Success)
            {
                return BuildResult.Fail("打包失败: " + build.ErrorMessage, result);
            }

            if (parameters.VerifyBuildResult)
            {
                string verifyError = VerifyBuildResult(collect, build);
                if (!string.IsNullOrEmpty(verifyError))
                {
                    return BuildResult.Fail(verifyError, result);
                }
            }

            progress?.Stage("交付", "按命名样式改名并搬进交付目录");
            watch = Stopwatch.StartNew();
            DeliverBundles(build, packageDirectory);
            DeliverRawFiles(collect, packageDirectory);
            watch.Stop();
            result.AddStage("交付", watch, parameters.FileNameStyle.ToString());

            result.Bundles.AddRange(build.Bundles);

            progress?.Stage("清单", "写出清单、可读 JSON、版本记录与包哈希");
            watch = Stopwatch.StartNew();
            ManifestWriter.WriteRuntimeArtifacts(
                collect,
                build,
                packageDirectory,
                parameters.PackageName,
                parameters.PackageVersion,
                parameters.FileNameStyle,
                parameters.ManifestEncryptor);
            result.ManifestPath = Path.Combine(
                packageDirectory,
                PackageFileNaming.GetManifestBinaryFileName(parameters.PackageName, parameters.PackageVersion));
            result.ManifestJsonPath = Path.Combine(
                packageDirectory,
                PackageFileNaming.GetManifestJsonFileName(parameters.PackageName, parameters.PackageVersion));
            result.SimulateManifestPath = Path.Combine(
                packageDirectory,
                PackageFileNaming.GetSimulateManifestFileName(parameters.PackageName, parameters.PackageVersion));
            watch.Stop();
            result.AddStage(
                "清单",
                watch,
                PackageFileNaming.GetManifestBinaryFileName(parameters.PackageName, parameters.PackageVersion)
                + " / "
                + PackageFileNaming.GetPackageVersionFileName(parameters.PackageName)
                + " / "
                + PackageFileNaming.GetPackageHashFileName(parameters.PackageName, parameters.PackageVersion));

            progress?.Stage("报告", "生成冗余与关键资源体积报告");
            watch = Stopwatch.StartNew();
            var logger = new NextLogger("Build", ELogLevel.Info);
            RedundancyReport redundancy = RedundancyReporter.Generate(collect);
            redundancy.Write(Path.Combine(
                packageDirectory,
                PackageFileNaming.GetRedundancyReportFileName(parameters.PackageName, parameters.PackageVersion)));
            CriticalBudgetReport budget = CriticalBudgetReporter.Analyze(
                collect, parameters.Config, parameters.Context != null ? parameters.Context.Source : null, logger);
            budget.Write(Path.Combine(
                packageDirectory,
                PackageFileNaming.GetCriticalBudgetReportFileName(parameters.PackageName, parameters.PackageVersion)));
            watch.Stop();
            result.AddStage(
                "报告",
                watch,
                "冗余 " + redundancy.Entries.Count + " 条 / 关键资源占比 " + budget.Ratio.ToString("0.###"));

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
                progress?.Stage("首包拷贝", "按拷贝选项写内置只读根");
                watch = Stopwatch.StartNew();
                string[] wantedTags = BundledCopyOptions.ParseTags(parameters.BundledCopyTags);
                if (BundledCopyOptions.IsByTags(parameters.BundledCopyOption) && wantedTags.Length == 0)
                {
                    return BuildResult.Fail("按标签拷贝首包时必须填写标签", result);
                }

                var bundleFileNames = new List<string>(result.Bundles.Count);
                for (int i = 0; i < result.Bundles.Count; i++)
                {
                    BundleArtifact artifact = result.Bundles[i];
                    if (BundledCopyOptions.IsByTags(parameters.BundledCopyOption))
                    {
                        manifest.TryGetBundle(artifact.BundleName, out BundleEntry entry);
                        if (entry == null || !BundledCopyOptions.HasAnyTag(entry.Tags, wantedTags))
                        {
                            continue;
                        }
                    }

                    bundleFileNames.Add(artifact.FileName);
                }

                result.StreamingAssetsDirectory = BuildPaths.GetStreamingAssetsDirectory(parameters.PackageName);
                if (string.Equals(
                        Path.GetFullPath(packageDirectory).TrimEnd(Path.DirectorySeparatorChar),
                        Path.GetFullPath(result.StreamingAssetsDirectory).TrimEnd(Path.DirectorySeparatorChar),
                        StringComparison.OrdinalIgnoreCase))
                {
                    watch.Stop();
                    result.AddStage("首包拷贝", watch, "输出目录即内置目录，无需拷贝");
                }
                else
                {
                    IReadOnlyList<string> copied = BuildPaths.CopyRuntimeArtifacts(
                        packageDirectory,
                        result.StreamingAssetsDirectory,
                        parameters.PackageName,
                        parameters.PackageVersion,
                        bundleFileNames,
                        BundledCopyOptions.ShouldClear(parameters.BundledCopyOption));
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

        /// <summary>是否还有未保存的场景：构建会读磁盘上的场景内容，未保存的改动不会进包。</summary>
        private static bool HasDirtyScenes()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                UnityEngine.SceneManagement.Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isDirty)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 校验引擎产物与计划集合一致：多出来的包（引擎按自身规则补的）与缺失的包都会让清单失真，必须报错。
        /// 与 YooAsset 的 TaskVerifyBuildResult 同语义。
        /// </summary>
        private static string VerifyBuildResult(CollectResult collect, BuildOutput build)
        {
            var planned = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < collect.Bundles.Count; i++)
            {
                planned.Add(collect.Bundles[i].BundleName);
            }

            var produced = new HashSet<string>(StringComparer.Ordinal);
            if (build.HasEngineBundleNames)
            {
                for (int i = 0; i < build.EngineBundleNames.Count; i++)
                {
                    produced.Add(build.EngineBundleNames[i]);
                }
            }
            else
            {
                for (int i = 0; i < build.Bundles.Count; i++)
                {
                    produced.Add(build.Bundles[i].BundleName);
                }
            }

            var unexpected = new List<string>();
            foreach (string name in produced)
            {
                if (!planned.Contains(name))
                {
                    unexpected.Add(name);
                }
            }

            var missing = new List<string>();
            foreach (string name in planned)
            {
                if (!produced.Contains(name))
                {
                    missing.Add(name);
                }
            }

            if (unexpected.Count == 0 && missing.Count == 0)
            {
                return string.Empty;
            }

            unexpected.Sort(StringComparer.Ordinal);
            missing.Sort(StringComparer.Ordinal);
            return "构建结果与计划不一致（多余: " + string.Join(",", unexpected)
                + "；缺失: " + string.Join(",", missing) + "）";
        }

        /// <summary>
        /// 把中间目录里的包体按命名样式改名后复制进交付目录。
        /// 必须复制而不是移动：中间目录是引擎的增量缓存，搬走文件会让下次构建退化成全量重建。
        /// </summary>
        /// <summary>
        /// 原生文件直接拷进交付目录：它们不进 AssetBundle，远端按文件名取，本地按文件名读。
        /// 落盘文件名取自收集结果，与清单里记录的一致——两处必须同名，否则运行期永远找不到文件。
        /// </summary>
        private static void DeliverRawFiles(CollectResult collect, string packageDirectory)
        {
            for (int i = 0; i < collect.RawFiles.Count; i++)
            {
                CollectedRawFile rawFile = collect.RawFiles[i];
                if (rawFile == null || string.IsNullOrEmpty(rawFile.FileName) || !File.Exists(rawFile.SourcePath))
                {
                    continue;
                }

                File.Copy(rawFile.SourcePath, Path.Combine(packageDirectory, rawFile.FileName), true);
            }
        }

        private static void DeliverBundles(BuildOutput build, string packageDirectory)
        {
            for (int i = 0; i < build.Bundles.Count; i++)
            {
                BundleArtifact artifact = build.Bundles[i];
                File.Copy(artifact.FilePath, Path.Combine(packageDirectory, artifact.FileName), true);
            }
        }
    }
}