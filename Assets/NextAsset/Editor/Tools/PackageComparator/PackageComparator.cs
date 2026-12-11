using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NextAsset.Manifest;

namespace NextAsset.Editor.Tools
{
    /// <summary>一个包体在一次版本对比里的变化。</summary>
    public enum EBundleChange
    {
        Added = 0,
        Changed = 1,
        Removed = 2,
    }

    /// <summary>单个包体的对比行。</summary>
    public sealed class BundleChange
    {
        public string BundleName;
        public EBundleChange Change;
        public long OldSize;
        public long NewSize;

        /// <summary>热更需要下载的字节：新增与变更按新体积计，移除为 0。</summary>
        public long DownloadBytes => Change == EBundleChange.Removed ? 0 : NewSize;
    }

    /// <summary>一次版本对比的汇总与明细。</summary>
    public sealed class PackageComparisonResult
    {
        public bool Success;
        public string Error = string.Empty;
        public string OldVersion = string.Empty;
        public string NewVersion = string.Empty;
        public long OldTotalBytes;
        public long NewTotalBytes;

        /// <summary>按包名排序的全部变化行。</summary>
        public List<BundleChange> Changes = new List<BundleChange>();

        public int AddedCount;
        public int ChangedCount;
        public int RemovedCount;

        /// <summary>热更下载量估算：新增 + 变更包体的新体积之和。</summary>
        public long DownloadBytes;

        /// <summary>可读摘要，窗口与批处理共用同一份措辞。</summary>
        public string Summary()
        {
            if (!Success)
            {
                return "对比失败: " + Error;
            }

            return "版本 " + OldVersion + " -> " + NewVersion
                + " / 新增 " + AddedCount
                + " 变更 " + ChangedCount
                + " 移除 " + RemovedCount
                + " / 下载 " + FormatBytes(DownloadBytes)
                + " / 总体积 " + FormatBytes(OldTotalBytes) + " -> " + FormatBytes(NewTotalBytes);
        }

        /// <summary>
        /// 紧凑 JSON：CI 产物与工单粘贴共用一份机器可读结果，不引入序列化依赖。
        /// </summary>
        public string ToJson()
        {
            var builder = new System.Text.StringBuilder(256);
            builder.Append('{');
            AppendField(builder, "success", Success ? "true" : "false");
            builder.Append(',');
            AppendField(builder, "error", Quote(Error));
            builder.Append(',');
            AppendField(builder, "oldVersion", Quote(OldVersion));
            builder.Append(',');
            AppendField(builder, "newVersion", Quote(NewVersion));
            builder.Append(',');
            AppendField(builder, "oldTotalBytes", OldTotalBytes.ToString(CultureInfo.InvariantCulture));
            builder.Append(',');
            AppendField(builder, "newTotalBytes", NewTotalBytes.ToString(CultureInfo.InvariantCulture));
            builder.Append(',');
            AppendField(builder, "downloadBytes", DownloadBytes.ToString(CultureInfo.InvariantCulture));
            builder.Append(',');
            AppendField(builder, "addedCount", AddedCount.ToString(CultureInfo.InvariantCulture));
            builder.Append(',');
            AppendField(builder, "changedCount", ChangedCount.ToString(CultureInfo.InvariantCulture));
            builder.Append(',');
            AppendField(builder, "removedCount", RemovedCount.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"changes\":[");
            for (int i = 0; i < Changes.Count; i++)
            {
                BundleChange change = Changes[i];
                if (i > 0)
                {
                    builder.Append(',');
                }

                builder.Append('{');
                AppendField(builder, "bundleName", Quote(change.BundleName));
                builder.Append(',');
                AppendField(builder, "change", Quote(ChangeName(change.Change)));
                builder.Append(',');
                AppendField(builder, "oldSize", change.OldSize.ToString(CultureInfo.InvariantCulture));
                builder.Append(',');
                AppendField(builder, "newSize", change.NewSize.ToString(CultureInfo.InvariantCulture));
                builder.Append(',');
                AppendField(builder, "downloadBytes", change.DownloadBytes.ToString(CultureInfo.InvariantCulture));
                builder.Append('}');
            }

            builder.Append("]}");
            return builder.ToString();
        }

        private static void AppendField(System.Text.StringBuilder builder, string name, string rawValue)
        {
            builder.Append('"').Append(name).Append("\":").Append(rawValue);
        }

        private static string ChangeName(EBundleChange change)
        {
            return change == EBundleChange.Added ? "added"
                : change == EBundleChange.Changed ? "changed"
                : "removed";
        }

        private static string Quote(string value)
        {
            if (value == null)
            {
                return "null";
            }

            var builder = new System.Text.StringBuilder(value.Length + 8);
            builder.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default: builder.Append(c); break;
                }
            }

            builder.Append('"');
            return builder.ToString();
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024)
            {
                return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            }

            double value = bytes;
            string[] units = { "B", "KB", "MB", "GB" };
            int unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }

            return value.ToString("F2", CultureInfo.InvariantCulture) + " " + units[unit];
        }
    }

    /// <summary>
    /// 两份交付目录的清单对比：按包体名对齐，内容不同（CRC 或哈希变化）记为变更。
    /// 只读目录，不解析加密清单——清单被加密时给出明确错误，而不是输出一份全新增的假结果。
    /// </summary>
    public static class PackageComparator
    {
        public static PackageComparisonResult CompareDirectories(
            string oldDirectory,
            string newDirectory,
            string packageName = null)
        {
            var result = new PackageComparisonResult();
            if (!TryLoadManifest(oldDirectory, packageName, out PackageManifest oldManifest, out string oldError))
            {
                result.Error = "旧版本清单读取失败: " + oldError;
                return result;
            }

            if (!TryLoadManifest(newDirectory, packageName, out PackageManifest newManifest, out string newError))
            {
                result.Error = "新版本清单读取失败: " + newError;
                return result;
            }

            return Compare(oldManifest, newManifest);
        }

        /// <summary>纯函数部分：两份已解析清单的差异。</summary>
        public static PackageComparisonResult Compare(PackageManifest oldManifest, PackageManifest newManifest)
        {
            var result = new PackageComparisonResult();
            if (oldManifest == null || newManifest == null)
            {
                result.Error = "缺少待对比的清单";
                return result;
            }

            result.OldVersion = oldManifest.PackageVersion;
            result.NewVersion = newManifest.PackageVersion;

            var oldByName = new Dictionary<string, BundleEntry>(StringComparer.Ordinal);
            for (int i = 0; i < oldManifest.Bundles.Count; i++)
            {
                BundleEntry entry = oldManifest.Bundles[i];
                result.OldTotalBytes += entry.FileSize;
                oldByName[entry.BundleName] = entry;
            }

            var newNames = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < newManifest.Bundles.Count; i++)
            {
                BundleEntry entry = newManifest.Bundles[i];
                result.NewTotalBytes += entry.FileSize;
                newNames.Add(entry.BundleName);
                if (!oldByName.TryGetValue(entry.BundleName, out BundleEntry oldEntry))
                {
                    result.Changes.Add(new BundleChange
                    {
                        BundleName = entry.BundleName,
                        Change = EBundleChange.Added,
                        NewSize = entry.FileSize,
                    });
                }
                else if (!SameContent(oldEntry, entry))
                {
                    result.Changes.Add(new BundleChange
                    {
                        BundleName = entry.BundleName,
                        Change = EBundleChange.Changed,
                        OldSize = oldEntry.FileSize,
                        NewSize = entry.FileSize,
                    });
                }
            }

            foreach (KeyValuePair<string, BundleEntry> pair in oldByName)
            {
                if (!newNames.Contains(pair.Key))
                {
                    result.Changes.Add(new BundleChange
                    {
                        BundleName = pair.Key,
                        Change = EBundleChange.Removed,
                        OldSize = pair.Value.FileSize,
                    });
                }
            }

            result.Changes.Sort((a, b) => string.CompareOrdinal(a.BundleName, b.BundleName));
            for (int i = 0; i < result.Changes.Count; i++)
            {
                BundleChange change = result.Changes[i];
                result.DownloadBytes += change.DownloadBytes;
                switch (change.Change)
                {
                    case EBundleChange.Added: result.AddedCount++; break;
                    case EBundleChange.Changed: result.ChangedCount++; break;
                    default: result.RemovedCount++; break;
                }
            }

            result.Success = true;
            return result;
        }

        /// <summary>
        /// 读取一个交付目录的清单：优先用 <c>{包名}.version</c> 定位具体版本，
        /// 没有版本文件时取目录里唯一的 <c>*.bytes</c>（排除模拟清单）。
        /// </summary>
        public static bool TryLoadManifest(
            string directory,
            string packageName,
            out PackageManifest manifest,
            out string error)
        {
            manifest = null;
            error = string.Empty;
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                error = "目录不存在: " + (directory ?? "（空）");
                return false;
            }

            if (!TryResolveManifestPath(directory, packageName, out string path, out error))
            {
                return false;
            }

            byte[] data = File.ReadAllBytes(path);
            if (ManifestDeserializer.TryRead(data, ManifestReadOptions.Default, out manifest, out error))
            {
                return true;
            }

            // 工具与测试也会写不带 CRC 封装的裸清单，但只有「确实没有 CRC 封装」才能降级：
            // 带封装却损坏的交付清单若用未校验读取，会解出一份看似合理的旧清单——
            // 对比器拿它算下载体积，等于用错误数字做发布决策。
            string integrityError = error;
            if (LooksLikeBareManifest(data)
                && ManifestDeserializer.TryRead(
                    data,
                    new ManifestReadOptions { VerifyIntegrity = false },
                    out manifest,
                    out error))
            {
                return true;
            }

            error = "完整性校验: " + integrityError + "；未校验读取: " + error
                + "（清单被加密时编辑器工具无法直接比对）";
            return false;
        }

        /// <summary>裸清单的首字段就是格式版本；带 CRC 封装时首字段是载荷，不会恰好等于当前版本。</summary>
        private static bool LooksLikeBareManifest(byte[] data)
        {
            if (data == null || data.Length < 4)
            {
                return false;
            }

            int formatVersion = data[0] | (data[1] << 8) | (data[2] << 16) | (data[3] << 24);
            return formatVersion == PackageManifest.CurrentFormatVersion;
        }

        private static bool TryResolveManifestPath(
            string directory,
            string packageName,
            out string path,
            out string error)
        {
            path = string.Empty;
            error = string.Empty;

            if (!string.IsNullOrEmpty(packageName))
            {
                string versionPath = Path.Combine(directory, PackageFileNaming.GetPackageVersionFileName(packageName));
                if (File.Exists(versionPath))
                {
                    string version = File.ReadAllText(versionPath).Trim();
                    string named = Path.Combine(
                        directory, PackageFileNaming.GetManifestBinaryFileName(packageName, version));
                    if (File.Exists(named))
                    {
                        path = named;
                        return true;
                    }
                }
            }

            string[] candidates = Directory.GetFiles(directory, "*" + PackageFileNaming.ManifestBinaryExtension);
            var usable = new List<string>();
            for (int i = 0; i < candidates.Length; i++)
            {
                if (candidates[i].EndsWith(PackageFileNaming.SimulateManifestExtension, StringComparison.Ordinal))
                {
                    continue;
                }

                usable.Add(candidates[i]);
            }

            if (usable.Count == 1)
            {
                path = usable[0];
                return true;
            }

            error = usable.Count == 0
                ? "目录里没有清单文件（*" + PackageFileNaming.ManifestBinaryExtension + "）: " + directory
                : "目录里有 " + usable.Count + " 份清单，无法确定用哪一份；请指定包名或保留唯一清单: " + directory;
            return false;
        }

        private static bool SameContent(BundleEntry oldEntry, BundleEntry newEntry)
        {
            if (oldEntry.FileCrc != 0 || newEntry.FileCrc != 0)
            {
                return oldEntry.FileCrc == newEntry.FileCrc && oldEntry.FileSize == newEntry.FileSize;
            }

            return string.Equals(oldEntry.FileHash, newEntry.FileHash, StringComparison.Ordinal)
                && oldEntry.FileSize == newEntry.FileSize;
        }
    }
}
