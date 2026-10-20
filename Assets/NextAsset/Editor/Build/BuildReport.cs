using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NextAsset.Editor.Collector;
using UnityEngine;

namespace NextAsset.Editor.Build
{
    /// <summary>构建报告中的包条目：包名、交付文件名、字节数、哈希、CRC32、包内资源数与标签。</summary>
    [Serializable]
    public sealed class BuildReportBundle
    {
        public string BundleName;
        public string FileName;
        public long Size;
        public string FileHash;
        public uint FileCrc;
        public int AssetCount;
        public string Tags;
    }

    /// <summary>构建报告中的资源条目：寻址键、工程路径、所属包与源文件字节数。</summary>
    [Serializable]
    public sealed class BuildReportAsset
    {
        public string Address;
        public string ProjectPath;
        public string BundleName;
        public long Size;
    }

    /// <summary>构建报告中的冗余条目：被两个及以上包共同依赖的资源。</summary>
    [Serializable]
    public sealed class BuildReportRedundancy
    {
        public string ProjectPath;
        public string BundleNames;
        public int DependentBundleCount;
    }

    /// <summary>
    /// 构建报告：一次成功构建的可复核快照，写成 build-report.json 供报告窗口与外部工具读取。
    /// 字段只记录结论，不参与运行时行为。
    /// </summary>
    [Serializable]
    public sealed class BuildReport
    {
        public string PackageName;
        public string PackageVersion;
        public string PackageNote;
        public string UnityVersion;
        public string BuildTarget;
        public string Pipeline;
        public string FileNameStyle;
        public string Compression;
        public string BuildTimeUtc;
        public string OutputDirectory;
        public string OutputCacheDirectory;
        public double BuildSeconds;
        public int AssetCount;
        public int BundleCount;
        public long TotalAssetBytes;
        public long TotalBundleBytes;
        public string CriticalTag;
        public long CriticalBytes;
        public double CriticalBudgetRatio;
        public bool CriticalBudgetExceeded;
        public List<BuildReportBundle> Bundles = new List<BuildReportBundle>();
        public List<BuildReportAsset> Assets = new List<BuildReportAsset>();
        public List<BuildReportRedundancy> Redundancies = new List<BuildReportRedundancy>();

        /// <summary>由参数、构建结论与收集结果组装报告；不写文件。</summary>
        public static BuildReport Create(BuildParameters parameters, string pipelineName, BuildResult result)
        {
            if (parameters == null)
            {
                throw new ArgumentNullException(nameof(parameters));
            }

            if (result == null)
            {
                throw new ArgumentNullException(nameof(result));
            }

            CollectResult collect = result.Collect;
            var report = new BuildReport
            {
                PackageName = parameters.PackageName ?? string.Empty,
                PackageVersion = parameters.PackageVersion ?? string.Empty,
                PackageNote = parameters.PackageNote ?? string.Empty,
                UnityVersion = Application.unityVersion,
                BuildTarget = parameters.BuildTarget.ToString(),
                Pipeline = pipelineName ?? string.Empty,
                FileNameStyle = parameters.FileNameStyle.ToString(),
                Compression = parameters.Compression.ToString(),
                BuildTimeUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                OutputDirectory = result.OutputDirectory ?? string.Empty,
                OutputCacheDirectory = string.IsNullOrEmpty(result.PackageRootDirectory)
                    ? string.Empty
                    : BuildPaths.GetPipelineOutputDirectory(result.PackageRootDirectory),
                BuildSeconds = result.TotalSeconds,
                BundleCount = result.Bundles.Count,
                TotalBundleBytes = result.TotalBundleBytes,
                CriticalTag = parameters.Config != null ? parameters.Config.CriticalTag : CollectorConfig.DefaultCriticalTag,
            };

            if (collect == null)
            {
                return report;
            }

            var bundleNameByAsset = BuildBundleMap(collect);
            var assetCountByBundle = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < collect.Assets.Count; i++)
            {
                string path = collect.Assets[i];
                if (!bundleNameByAsset.TryGetValue(path, out string bundleName))
                {
                    continue;
                }

                assetCountByBundle.TryGetValue(bundleName, out int count);
                assetCountByBundle[bundleName] = count + 1;
            }

            for (int i = 0; i < result.Bundles.Count; i++)
            {
                BundleArtifact artifact = result.Bundles[i];
                assetCountByBundle.TryGetValue(artifact.BundleName, out int assetCount);
                report.Bundles.Add(new BuildReportBundle
                {
                    BundleName = artifact.BundleName,
                    FileName = artifact.FileName,
                    Size = artifact.Size,
                    FileHash = artifact.Hash,
                    FileCrc = artifact.FileCrc,
                    AssetCount = assetCount,
                    Tags = TagsOf(collect, artifact.BundleName),
                });
            }

            for (int i = 0; i < collect.Assets.Count; i++)
            {
                string path = collect.Assets[i];
                collect.AddressByPath.TryGetValue(path, out string address);
                bundleNameByAsset.TryGetValue(path, out string bundleName);
                long size = parameters.GetAssetSize(path);
                report.TotalAssetBytes += size;
                report.Assets.Add(new BuildReportAsset
                {
                    Address = address ?? string.Empty,
                    ProjectPath = path,
                    BundleName = bundleName ?? string.Empty,
                    Size = size,
                });
            }

            report.AssetCount = report.Assets.Count;
            RedundancyReport redundancy = RedundancyReporter.Generate(collect);
            for (int i = 0; i < redundancy.Entries.Count; i++)
            {
                RedundancyEntry entry = redundancy.Entries[i];
                report.Redundancies.Add(new BuildReportRedundancy
                {
                    ProjectPath = entry.AssetPath,
                    BundleNames = string.Join(",", entry.BundleNames),
                    DependentBundleCount = entry.DependentBundleCount,
                });
            }

            CriticalBudgetReport budget = CriticalBudgetReporter.Analyze(
                collect, parameters.Config, parameters.Context != null ? parameters.Context.Source : null);
            report.CriticalBytes = budget.CriticalBytes;
            report.CriticalBudgetRatio = budget.Ratio;
            report.CriticalBudgetExceeded = budget.Exceeded;
            return report;
        }

        /// <summary>把报告写为带缩进的 JSON；目录不存在时创建。</summary>
        public static void Write(string filePath, BuildReport report)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                throw new ArgumentException("报告路径不得为空", nameof(filePath));
            }

            if (report == null)
            {
                throw new ArgumentNullException(nameof(report));
            }

            string directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(filePath, JsonUtility.ToJson(report, true));
        }

        /// <summary>读取报告；文件缺失或内容非法时返回假并给出可读原因。</summary>
        public static bool TryRead(string filePath, out BuildReport report, out string error)
        {
            report = null;
            error = string.Empty;
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                error = "报告文件不存在: " + filePath;
                return false;
            }

            try
            {
                string json = File.ReadAllText(filePath);
                report = JsonUtility.FromJson<BuildReport>(json);
            }
            catch (Exception exception)
            {
                error = "报告解析失败: " + exception.Message;
                return false;
            }

            if (report == null)
            {
                error = "报告内容为空: " + filePath;
                return false;
            }

            if (report.Bundles == null)
            {
                report.Bundles = new List<BuildReportBundle>();
            }

            if (report.Assets == null)
            {
                report.Assets = new List<BuildReportAsset>();
            }

            if (report.Redundancies == null)
            {
                report.Redundancies = new List<BuildReportRedundancy>();
            }

            return true;
        }

        private static Dictionary<string, string> BuildBundleMap(CollectResult collect)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < collect.Bundles.Count; i++)
            {
                CollectedBundle bundle = collect.Bundles[i];
                for (int a = 0; a < bundle.AssetPaths.Count; a++)
                {
                    map[bundle.AssetPaths[a]] = bundle.BundleName;
                }
            }

            return map;
        }

        private static string TagsOf(CollectResult collect, string bundleName)
        {
            for (int i = 0; i < collect.Bundles.Count; i++)
            {
                if (string.Equals(collect.Bundles[i].BundleName, bundleName, StringComparison.Ordinal))
                {
                    return string.Join(",", collect.Bundles[i].Tags);
                }
            }

            return string.Empty;
        }
    }
}
