using System;
using System.Collections.Generic;
using System.Diagnostics;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using UnityEditor;

namespace NextAsset.Editor.Build
{
    /// <summary>构建进度回调：阶段切换与阶段内进度；窗口实现为进度条，测试可传空。</summary>
    public interface IBuildProgress
    {
        void Stage(string stageName, string detail);

        void Progress(float progress, string info);
    }

    /// <summary>一次构建的输入参数；由构建设置资产与窗口组合而成。</summary>
    public sealed class BuildParameters
    {
        public CollectorConfig Config { get; set; }

        public CollectorContext Context { get; set; }

        public string PackageName { get; set; } = "core";

        public string PackageVersion { get; set; } = "1.0.0";

        /// <summary>包备注：只写进构建报告，不参与运行期。</summary>
        public string PackageNote { get; set; } = string.Empty;

        /// <summary>
        /// 包根目录：其下 `OutputCache` 放引擎中间产物、`&lt;版本&gt;` 放交付产物（包体、清单、版本、包哈希与报告）。
        /// </summary>
        public string OutputDirectory { get; set; } = string.Empty;

        public BuildTarget BuildTarget { get; set; } = BuildTarget.NoTarget;

        public EBundleCompression Compression { get; set; } = EBundleCompression.LZ4;

        /// <summary>包体导出命名样式：哈希名、包名或包名+哈希。</summary>
        public EFileNameStyle FileNameStyle { get; set; } = EFileNameStyle.BundleName;

        /// <summary>打包前是否清空交付目录（`&lt;包根&gt;/&lt;版本&gt;`），避免旧包残留被当作本次产物。</summary>
        public bool CleanOutput { get; set; } = true;

        /// <summary>是否连引擎中间产物一起清空；关闭时复用 OutputCache 做增量构建。</summary>
        public bool ClearBuildCache { get; set; }

        /// <summary>首包拷贝选项：不拷贝、全量或按标签，并可选是否先清空目标目录。</summary>
        public EBundledCopyOption BundledCopyOption { get; set; } = EBundledCopyOption.None;

        /// <summary>按标签拷贝时的标签集合（分号分隔）。</summary>
        public string BundledCopyTags { get; set; } = string.Empty;

        /// <summary>是否校验引擎产物与计划包集合一致；默认开启。</summary>
        public bool VerifyBuildResult { get; set; } = true;

        /// <summary>是否检查资源路径里的 Unicode 格式控制字符；默认开启。</summary>
        public bool EnableAssetPathValidation { get; set; } = true;

        /// <summary>是否让被多个包共享的资源单独成包；关闭时只在首个包里保留一份。</summary>
        public bool PackSharedAssetsAlone { get; set; }

        /// <summary>是否会把运行期产物写进内置只读根；由拷贝选项派生，避免两个开关互相矛盾。</summary>
        public bool CopyToStreamingAssets => BundledCopyOption != EBundledCopyOption.None;

        public string SimulateCacheDirectory { get; set; } = string.Empty;

        /// <summary>可选的资源依赖缓存库；为 null 时每次实时查询。</summary>
        public AssetDependencyDatabase DependencyDatabase { get; set; }

        /// <summary>包体加密器；为 null 时原样落盘。</summary>
        public IBundleEncryptor BundleEncryptor { get; set; }

        /// <summary>清单加密器；为 null 时原样落盘。</summary>
        public IManifestEncryptor ManifestEncryptor { get; set; }

        /// <summary>按工程路径取资源字节大小；来源缺失时返回 0。</summary>
        public long GetAssetSize(string assetPath)
        {
            return Context != null && Context.Source != null ? Context.Source.GetFileSize(assetPath) : 0L;
        }
    }

    /// <summary>构建阶段记录：名称、耗时与可读结论。</summary>
    public sealed class BuildStage
    {
        public BuildStage(string name, double seconds, string note)
        {
            Name = name ?? string.Empty;
            Seconds = seconds;
            Note = note ?? string.Empty;
        }

        public string Name { get; }

        public double Seconds { get; }

        public string Note { get; }
    }

    /// <summary>构建结论：成功标志、失败原因、收集结果、包体产物、阶段耗时与清单/报告路径。</summary>
    public sealed class BuildResult
    {
        public bool Success { get; set; }

        public string ErrorMessage { get; set; } = string.Empty;

        public CollectResult Collect { get; set; }

        public List<BundleArtifact> Bundles { get; } = new List<BundleArtifact>();

        public List<BuildStage> Stages { get; } = new List<BuildStage>();

        /// <summary>交付目录：`&lt;包根&gt;/&lt;版本&gt;`。</summary>
        public string OutputDirectory { get; set; } = string.Empty;

        /// <summary>包根目录：`Bundles/&lt;平台&gt;/&lt;包名&gt;`。</summary>
        public string PackageRootDirectory { get; set; } = string.Empty;

        public string ManifestPath { get; set; } = string.Empty;

        /// <summary>可读 JSON 清单路径；与二进制清单同源同字段，只用于排查。</summary>
        public string ManifestJsonPath { get; set; } = string.Empty;

        public string SimulateManifestPath { get; set; } = string.Empty;

        public string ReportPath { get; set; } = string.Empty;

        public string StreamingAssetsDirectory { get; set; } = string.Empty;

        public PackageManifest Manifest { get; set; }

        public SimulateManifest SimulateManifest { get; set; }

        public BuildReport Report { get; set; }

        public long TotalBundleBytes
        {
            get
            {
                long total = 0L;
                for (int i = 0; i < Bundles.Count; i++)
                {
                    total += Bundles[i].Size;
                }

                return total;
            }
        }

        public double TotalSeconds
        {
            get
            {
                double total = 0.0;
                for (int i = 0; i < Stages.Count; i++)
                {
                    total += Stages[i].Seconds;
                }

                return total;
            }
        }

        /// <summary>记录一个阶段的耗时；watch 为 null 时按零秒记录。</summary>
        public void AddStage(string name, Stopwatch watch, string note)
        {
            Stages.Add(new BuildStage(name, watch != null ? watch.Elapsed.TotalSeconds : 0.0, note));
        }

        /// <summary>构造失败结论；传入既有结果时保留已记录阶段与产物，便于窗口定位失败位置。</summary>
        public static BuildResult Fail(string message, BuildResult result = null)
        {
            if (result == null)
            {
                result = new BuildResult();
            }

            result.Success = false;
            result.ErrorMessage = string.IsNullOrEmpty(message) ? "构建失败" : message;
            return result;
        }
    }

    /// <summary>构建管线：输入构建参数，输出构建结论；实现必须是同步的，由窗口驱动进度条。</summary>
    public interface IBuildPipeline
    {
        string Name { get; }

        BuildResult Run(BuildParameters parameters, IBuildProgress progress);
    }
}