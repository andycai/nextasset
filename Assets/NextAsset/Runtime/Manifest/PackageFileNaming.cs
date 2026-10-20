using System;

namespace NextAsset.Manifest
{
    /// <summary>
    /// 包级产物的文件名规则：清单、清单 JSON、包哈希、版本记录与报告都以包名为前缀。
    /// 命名与 YooAsset 的 YooAssetConfiguration 一致（`{包名}_{版本}.bytes` / `{包名}_{版本}.hash` / `{包名}.version`），
    /// 编辑器写出与运行期读取共用同一实现。
    /// </summary>
    public static class PackageFileNaming
    {
        public const string ManifestBinaryExtension = ".bytes";

        public const string ManifestJsonExtension = ".json";

        public const string PackageHashExtension = ".hash";

        public const string PackageVersionExtension = ".version";

        public const string BuildReportExtension = ".report";

        public const string SimulateManifestExtension = ".simulate.bytes";

        public const string RedundancyReportExtension = ".redundancy.txt";

        public const string CriticalBudgetReportExtension = ".critical-budget.txt";

        /// <summary>清单二进制文件名：`{包名}_{版本}.bytes`。</summary>
        public static string GetManifestBinaryFileName(string packageName, string version)
        {
            return Prefix(packageName, version) + ManifestBinaryExtension;
        }

        /// <summary>可读清单文件名：`{包名}_{版本}.json`，与二进制同源同字段，只用于排查。</summary>
        public static string GetManifestJsonFileName(string packageName, string version)
        {
            return Prefix(packageName, version) + ManifestJsonExtension;
        }

        /// <summary>包哈希文件名：`{包名}_{版本}.hash`，内容是清单二进制的 CRC32。</summary>
        public static string GetPackageHashFileName(string packageName, string version)
        {
            return Prefix(packageName, version) + PackageHashExtension;
        }

        /// <summary>版本记录文件名：`{包名}.version`，内容是当前有效版本号。</summary>
        public static string GetPackageVersionFileName(string packageName)
        {
            return Sanitize(packageName) + PackageVersionExtension;
        }

        /// <summary>构建报告文件名：`{包名}_{版本}.report`（JSON 内容）。</summary>
        public static string GetBuildReportFileName(string packageName, string version)
        {
            return Prefix(packageName, version) + BuildReportExtension;
        }

        /// <summary>编辑器模拟清单文件名：`{包名}_{版本}.simulate.bytes`。</summary>
        public static string GetSimulateManifestFileName(string packageName, string version)
        {
            return Prefix(packageName, version) + SimulateManifestExtension;
        }

        /// <summary>冗余报告文件名：`{包名}_{版本}.redundancy.txt`。</summary>
        public static string GetRedundancyReportFileName(string packageName, string version)
        {
            return Prefix(packageName, version) + RedundancyReportExtension;
        }

        /// <summary>关键资源体积报告文件名：`{包名}_{版本}.critical-budget.txt`。</summary>
        public static string GetCriticalBudgetReportFileName(string packageName, string version)
        {
            return Prefix(packageName, version) + CriticalBudgetReportExtension;
        }

        /// <summary>把包名转为安全的文件名片段：只去掉路径分隔符，保留大小写与其余字符。</summary>
        public static string Sanitize(string packageName)
        {
            if (string.IsNullOrEmpty(packageName))
            {
                return "core";
            }

            return packageName.Replace('/', '_').Replace('\\', '_');
        }

        private static string Prefix(string packageName, string version)
        {
            if (string.IsNullOrEmpty(version))
            {
                throw new ArgumentException("包版本不得为空", nameof(version));
            }

            return Sanitize(packageName) + "_" + version;
        }
    }
}
