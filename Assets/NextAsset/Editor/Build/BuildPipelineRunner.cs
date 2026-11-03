using System;
using System.Collections.Generic;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using NextAsset.Utility;

namespace NextAsset.Editor.Build
{
    /// <summary>一个包体产物：逻辑包名、磁盘上的物理文件名、构建输出路径、内容哈希、CRC32 与字节数。</summary>
    public sealed class BundleArtifact
    {
        public BundleArtifact(string bundleName, string filePath, string hash, long size)
            : this(bundleName, bundleName, filePath, hash, 0u, size)
        {
        }

        public BundleArtifact(
            string bundleName,
            string fileName,
            string filePath,
            string hash,
            uint fileCrc,
            long size)
        {
            BundleName = bundleName ?? throw new ArgumentNullException(nameof(bundleName));
            FileName = string.IsNullOrEmpty(fileName) ? BundleName : fileName;
            FilePath = filePath ?? string.Empty;
            Hash = hash ?? string.Empty;
            FileCrc = fileCrc;
            Size = size;
        }

        public string BundleName { get; }

        /// <summary>交付目录里的物理文件名：由清单的命名样式派生。</summary>
        public string FileName { get; }

        /// <summary>构建输出路径（引擎中间产物目录里的原文件）；交付时会移动到交付目录。</summary>
        public string FilePath { get; }

        public string Hash { get; }

        /// <summary>文件 CRC32；下载端据此校验。</summary>
        public uint FileCrc { get; }

        public long Size { get; }
    }

    /// <summary>
    /// 一次整批写出的结论：产物列表，以及引擎自报的包集合（可空）。
    /// 引擎会按自身规则补出计划外的包（例如内置着色器单包），只比对产物会漏掉这一类；
    /// 写出实现能拿到引擎结论时必须报告，拿不到时传 null 表示「不报告」。
    /// </summary>
    public sealed class BundleWriteResult
    {
        public BundleWriteResult(IReadOnlyList<BundleArtifact> artifacts, IReadOnlyList<string> engineBundleNames = null)
        {
            Artifacts = artifacts;
            EngineBundleNames = engineBundleNames;
        }

        public IReadOnlyList<BundleArtifact> Artifacts { get; }

        /// <summary>引擎实际产出的包名；null 表示写出实现不报告，构建结果校验回落到产物集合。</summary>
        public IReadOnlyList<string> EngineBundleNames { get; }
    }

    /// <summary>构建结论：成功标志、错误描述与全部包体产物。</summary>
    public sealed class BuildOutput
    {
        public bool Success { get; set; }

        public string ErrorMessage { get; set; } = string.Empty;

        public List<BundleArtifact> Bundles { get; } = new List<BundleArtifact>();

        /// <summary>引擎自报的包名；写出实现不报告时为空，构建结果校验回落到产物集合。</summary>
        public List<string> EngineBundleNames { get; } = new List<string>();

        public bool HasEngineBundleNames => EngineBundleNames.Count > 0;
    }

    /// <summary>包体写出抽象：一次调用写出整批包；真实构建用引擎构建管线，测试用确定性桩。</summary>
    public interface IBundlePayloadWriter
    {
        BundleWriteResult WriteAll(IReadOnlyList<CollectedBundle> bundles, string outputDirectory);
    }

    /// <summary>构建管线执行：按收集结果的包划分逐个写出包体，任一步失败即整体失败。</summary>
    public sealed class BuildPipelineRunner
    {
        public BuildOutput Run(CollectResult collect, string outputDirectory, IBundlePayloadWriter writer)
        {
            var output = new BuildOutput();
            if (collect == null)
            {
                output.ErrorMessage = "收集结果为空";
                return output;
            }

            if (!collect.Success)
            {
                output.ErrorMessage = "收集未成功，拒绝构建: " + collect.ErrorMessage;
                return output;
            }

            if (writer == null)
            {
                output.ErrorMessage = "缺少包体写出实现";
                return output;
            }

            if (string.IsNullOrEmpty(outputDirectory))
            {
                output.ErrorMessage = "输出目录为空";
                return output;
            }

            try
            {
                BuildPaths.RequireManagedPath(outputDirectory);
                foreach (var bundle in collect.Bundles) BuildPaths.ValidateSegment(bundle.BundleName);
                BundleWriteResult written = writer.WriteAll(collect.Bundles, outputDirectory);
                if (written == null || written.Artifacts == null)
                {
                    output.ErrorMessage = "包体写出未返回产物";
                    return output;
                }

                if (written.EngineBundleNames != null)
                {
                    output.EngineBundleNames.AddRange(written.EngineBundleNames);
                }

                IReadOnlyList<BundleArtifact> artifacts = written.Artifacts;

                // 产物与包必须一一对应：名字对不上时清单里的哈希会指错包，必须在写清单前失败。
                if (artifacts.Count != collect.Bundles.Count)
                {
                    output.ErrorMessage = "包体产物数量与包数量不一致: "
                        + artifacts.Count + " / " + collect.Bundles.Count;
                    return output;
                }

                var artifactByName = new Dictionary<string, BundleArtifact>(StringComparer.Ordinal);
                var fileNameOwner = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int i = 0; i < artifacts.Count; i++)
                {
                    BundleArtifact artifact = artifacts[i];
                    if (artifact == null)
                    {
                        output.ErrorMessage = "包体写出返回了空产物";
                        return output;
                    }

                    if (artifactByName.ContainsKey(artifact.BundleName))
                    {
                        output.ErrorMessage = "包体写出返回了重复包名: " + artifact.BundleName;
                        return output;
                    }

                    // 物理文件名相撞时后写覆盖前写，清单里两个包会指向同一份字节；必须在写清单前拦住。
                    if (fileNameOwner.TryGetValue(artifact.FileName, out string owner))
                    {
                        output.ErrorMessage = "包体文件名冲突: " + artifact.FileName + "（" + owner + " / " + artifact.BundleName + "）";
                        return output;
                    }

                    fileNameOwner[artifact.FileName] = artifact.BundleName;
                    artifactByName[artifact.BundleName] = artifact;
                }

                for (int i = 0; i < collect.Bundles.Count; i++)
                {
                    CollectedBundle bundle = collect.Bundles[i];
                    if (!artifactByName.TryGetValue(bundle.BundleName, out BundleArtifact artifact))
                    {
                        output.ErrorMessage = "包体写出未返回产物: " + bundle.BundleName;
                        return output;
                    }

                    output.Bundles.Add(artifact);
                }
            }
            catch (Exception exception)
            {
                output.Bundles.Clear();
                output.ErrorMessage = "构建失败: " + exception.Message;
                return output;
            }

            output.Success = true;
            return output;
        }

        /// <summary>一次完整构建的结论：收集、包体、真机/模拟清单、版本记录、包哈希与两份人类可读报告。</summary>
        public sealed class BuildRunResult
        {
            public CollectResult Collect { get; set; }

            public BuildOutput Build { get; set; }

            public string RedundancyReportPath { get; set; } = string.Empty;

            public string CriticalBudgetReportPath { get; set; } = string.Empty;

            public bool Success => Build != null && Build.Success;

            public string ErrorMessage => Build != null ? Build.ErrorMessage : "构建未执行";
        }

        /// <summary>收集、打包、写出运行期产物与两份报告；任一步失败即短路并返回失败结论。</summary>
        public BuildRunResult RunFull(
            CollectorConfig config,
            CollectorContext context,
            string outputDirectory,
            IBundlePayloadWriter writer,
            NextLogger logger = null,
            string packageName = null,
            string packageVersion = "1.0.0",
            EFileNameStyle fileNameStyle = EFileNameStyle.HashName)
        {
            var run = new BuildRunResult();
            run.Collect = CollectorRunner.Run(config, context, packageName);
            if (!run.Collect.Success)
            {
                run.Build = new BuildOutput { ErrorMessage = "收集失败: " + run.Collect.ErrorMessage };
                return run;
            }

            run.Build = Run(run.Collect, outputDirectory, writer);
            if (!run.Build.Success)
            {
                return run;
            }

            string resolvedPackage = string.IsNullOrEmpty(packageName)
                ? config.FirstPackage.Name
                : packageName;
            ManifestWriter.WriteRuntimeArtifacts(
                run.Collect,
                run.Build,
                outputDirectory,
                resolvedPackage,
                packageVersion,
                fileNameStyle);

            RedundancyReport redundancy = RedundancyReporter.Generate(run.Collect);
            run.RedundancyReportPath = System.IO.Path.Combine(
                outputDirectory, PackageFileNaming.GetRedundancyReportFileName(resolvedPackage, packageVersion));
            redundancy.Write(run.RedundancyReportPath);

            CriticalBudgetReport budget = CriticalBudgetReporter.Analyze(run.Collect, config, context.Source, logger);
            run.CriticalBudgetReportPath = System.IO.Path.Combine(
                outputDirectory, PackageFileNaming.GetCriticalBudgetReportFileName(resolvedPackage, packageVersion));
            budget.Write(run.CriticalBudgetReportPath);
            return run;
        }
    }
}
