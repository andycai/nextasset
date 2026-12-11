using System;
using System.Collections.Generic;
using System.Globalization;
using NextAsset.Loading;
using UnityEngine;

namespace NextAsset.Diagnostics
{
    /// <summary>单个包体的诊断快照。</summary>
    [Serializable]
    public sealed class DiagnosticBundle
    {
        public string BundleName;
        public string FileName;
        public int ProviderCount;
        public int EffectivePriority;
        public bool IsLoaded;
        public bool IsFailed;
        public string Error;
    }

    /// <summary>单个包的诊断快照。</summary>
    [Serializable]
    public sealed class DiagnosticPackage
    {
        public string PackageName;
        public string Mode;
        public string Version;
        public int FormatVersion;
        public int ProviderCount;
        public int PendingCount;
        public int RunningCount;
        public int AssetCount;
        public int BundleCount;
        public List<DiagnosticBundle> Bundles = new List<DiagnosticBundle>();
    }

    /// <summary>
    /// 诊断快照：与 <see cref="PackageDiagnostics"/> 的文本转储同源，但保留结构，
    /// 供编辑器经 PlayerConnection 向真机采样并按字段检查（文本只能靠正则猜）。
    /// 只读采集，不含本地绝对路径。
    /// </summary>
    [Serializable]
    public sealed class DiagnosticReport
    {
        public const int CurrentProtocolVersion = 1;

        public int ProtocolVersion = CurrentProtocolVersion;
        public string GeneratedAtUtc;
        public string UnityVersion;
        public string Platform;
        public bool IsEditor;
        public List<DiagnosticPackage> Packages = new List<DiagnosticPackage>();

        /// <summary>采集当前已注册的全部包；failuresOnly 为真时只保留失败的包体。</summary>
        public static DiagnosticReport Capture(bool failuresOnly = false)
        {
            IReadOnlyList<string> names = NextAssetSystem.RegisteredPackageNames;
            var packages = new List<ResourcePackage>(names.Count);
            for (int i = 0; i < names.Count; i++)
            {
                ResourcePackage package = NextAssetSystem.GetPackage(names[i]);
                if (package != null)
                {
                    packages.Add(package);
                }
            }

            return Capture(packages, failuresOnly);
        }

        /// <summary>采集给定包的快照；编辑器之外的宿主也用这个入口。</summary>
        public static DiagnosticReport Capture(IReadOnlyList<ResourcePackage> packages, bool failuresOnly = false)
        {
            var report = NewHeader();
            if (packages == null)
            {
                return report;
            }

            for (int i = 0; i < packages.Count; i++)
            {
                ResourcePackage package = packages[i];
                if (package != null)
                {
                    report.Packages.Add(CapturePackage(package, failuresOnly));
                }
            }

            return report;
        }

        /// <summary>包体快照；不做筛选（编辑器窗口按行过滤比重新采样更省往返）。</summary>
        public static DiagnosticPackage CapturePackage(ResourcePackage package, bool failuresOnly = false)
        {
            if (package == null)
            {
                return null;
            }

            var snapshot = new DiagnosticPackage
            {
                PackageName = package.PackageName,
                Mode = package.Mode.ToString(),
                ProviderCount = package.ProviderCount,
                PendingCount = package.Scheduler.PendingCount,
                RunningCount = package.Scheduler.RunningCount,
            };

            if (package.Manifest != null)
            {
                snapshot.Version = package.Manifest.PackageVersion;
                snapshot.FormatVersion = package.Manifest.FormatVersion;
                snapshot.AssetCount = package.Manifest.Assets.Count;
                snapshot.BundleCount = package.Manifest.Bundles.Count;
            }

            IReadOnlyList<BundleLoader> loaders = package.Cache.Loaders;
            for (int i = 0; i < loaders.Count; i++)
            {
                BundleLoader loader = loaders[i];
                if (failuresOnly && !loader.IsFailed)
                {
                    continue;
                }

                snapshot.Bundles.Add(new DiagnosticBundle
                {
                    BundleName = loader.BundleName,
                    FileName = loader.FileName,
                    ProviderCount = loader.ProviderCount,
                    EffectivePriority = loader.EffectivePriority,
                    IsLoaded = loader.IsLoaded,
                    IsFailed = loader.IsFailed,
                    Error = loader.Error ?? string.Empty,
                });
            }

            return snapshot;
        }

        public int BundleCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < Packages.Count; i++)
                {
                    count += Packages[i].Bundles.Count;
                }

                return count;
            }
        }

        public int FailedBundleCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < Packages.Count; i++)
                {
                    List<DiagnosticBundle> bundles = Packages[i].Bundles;
                    for (int b = 0; b < bundles.Count; b++)
                    {
                        if (bundles[b].IsFailed)
                        {
                            count++;
                        }
                    }
                }

                return count;
            }
        }

        public static string ToJson(DiagnosticReport report)
        {
            return report == null ? string.Empty : JsonUtility.ToJson(report, true);
        }

        public static bool TryParse(string json, out DiagnosticReport report, out string error)
        {
            report = null;
            error = string.Empty;
            if (string.IsNullOrEmpty(json))
            {
                error = "采样内容为空";
                return false;
            }

            try
            {
                report = JsonUtility.FromJson<DiagnosticReport>(json);
            }
            catch (Exception exception)
            {
                error = "采样内容不是合法快照: " + exception.Message;
                return false;
            }

            if (report == null || report.ProtocolVersion != CurrentProtocolVersion)
            {
                error = report == null
                    ? "采样内容解析为空"
                    : "协议版本不匹配：期望 " + CurrentProtocolVersion + "，收到 " + report.ProtocolVersion;
                report = null;
                return false;
            }

            return true;
        }

        private static DiagnosticReport NewHeader()
        {
            return new DiagnosticReport
            {
                GeneratedAtUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                UnityVersion = Application.unityVersion,
                Platform = Application.platform.ToString(),
                IsEditor = Application.isEditor,
            };
        }
    }
}
