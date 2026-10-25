using System;
using System.Collections.Generic;
using NextAsset.FileAccess;
using NextAsset.Manifest;

namespace NextAsset.Download
{
    /// <summary>一个待下载包条目及其判定理由。</summary>
    public sealed class DownloadPlanEntry
    {
        public DownloadPlanEntry(BundleEntry bundle, EDownloadPlanReason reason, long size)
        {
            Bundle = bundle;
            Reason = reason;
            Size = size;
        }

        public BundleEntry Bundle { get; }

        public EDownloadPlanReason Reason { get; }

        /// <summary>该条目按清单记录的文件大小；未知时为清单里的值（可能为 0）。</summary>
        public long Size { get; }
    }

    /// <summary>计划中单个条目的判定理由：本地缺失、大小不符，或按调用方要求强制下载。</summary>
    public enum EDownloadPlanReason
    {
        Missing = 0,
        SizeMismatch = 1,
        Forced = 2,
    }

    /// <summary>
    /// 增量下载计划：把「远端清单里有哪些包」变成「本地实际还缺哪些包」。
    /// <para>
    /// 判定只看两件本地事实：文件是否存在、大小是否与清单一致。内容是否被篡改交给下载后的 CRC32 校验，
    /// 计划阶段不读全文件——否则算一次增量要把本地所有包重读一遍，收益会被自己吃掉。
    /// </para>
    /// <para>
    /// 无法给出可靠结论的条目一律按「需要下载」处理：宁可就地重下，也不要因为本地判定失误而漏包。
    /// </para>
    /// </summary>
    public static class DownloadPlan
    {
        /// <summary>按标签筛选需要下载的条目。</summary>
        public static IReadOnlyList<DownloadPlanEntry> ForTags(
            PackageManifest manifest,
            string[] tags,
            IFileAccess local,
            bool forceAll = false)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            var plan = new List<DownloadPlanEntry>();
            BundleEntry[] bundles = manifest.Bundles;
            for (int i = 0; i < bundles.Length; i++)
            {
                BundleEntry bundle = bundles[i];
                if (bundle == null || !MatchesTags(bundle.Tags, tags))
                {
                    continue;
                }

                AddEntry(manifest, bundle, local, forceAll, plan);
            }

            return plan;
        }

        /// <summary>按资源寻址键（含依赖闭包）筛选需要下载的条目。</summary>
        public static IReadOnlyList<DownloadPlanEntry> ForAssetAddresses(
            PackageManifest manifest,
            string[] addresses,
            IFileAccess local,
            bool forceAll = false)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            var plan = new List<DownloadPlanEntry>();
            var included = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < addresses.Length; i++)
            {
                if (!manifest.TryGetAsset(addresses[i], out AssetEntry asset))
                {
                    continue;
                }

                AddWithDependencies(manifest, asset.BundleIndex, local, forceAll, included, plan);
            }

            return plan;
        }

        /// <summary>计划中所有条目的清单大小之和（字节）。</summary>
        public static long TotalSize(IReadOnlyList<DownloadPlanEntry> plan)
        {
            long total = 0;
            if (plan != null)
            {
                for (int i = 0; i < plan.Count; i++)
                {
                    if (plan[i].Size > 0)
                    {
                        total += plan[i].Size;
                    }
                }
            }

            return total;
        }

        internal static void AddWithDependencies(
            PackageManifest manifest,
            int bundleIndex,
            IFileAccess local,
            bool forceAll,
            HashSet<string> included,
            List<DownloadPlanEntry> plan)
        {
            if (bundleIndex < 0 || bundleIndex >= manifest.Bundles.Length)
            {
                return;
            }

            BundleEntry bundle = manifest.Bundles[bundleIndex];
            if (bundle == null || !included.Add(bundle.BundleName))
            {
                return;
            }

            AddEntry(manifest, bundle, local, forceAll, plan);

            AssetEntry[] assets = manifest.Assets;
            for (int i = 0; i < assets.Length; i++)
            {
                if (assets[i] == null || assets[i].BundleIndex != bundleIndex)
                {
                    continue;
                }

                int[] dependencies = assets[i].DependencyBundleIndices;
                for (int d = 0; d < dependencies.Length; d++)
                {
                    AddWithDependencies(manifest, dependencies[d], local, forceAll, included, plan);
                }
            }
        }

        private static void AddEntry(
            PackageManifest manifest,
            BundleEntry bundle,
            IFileAccess local,
            bool forceAll,
            List<DownloadPlanEntry> plan)
        {
            EDownloadPlanReason reason = Decide(bundle, manifest.OutputNameStyle, local, forceAll, out long size);
            if (reason == (EDownloadPlanReason)(-1))
            {
                return;
            }

            plan.Add(new DownloadPlanEntry(bundle, reason, size));
        }

        /// <summary>判定单个条目：返回 (EDownloadPlanReason)(-1) 表示本地已是最新、无需下载。</summary>
        private static EDownloadPlanReason Decide(
            BundleEntry bundle,
            EFileNameStyle style,
            IFileAccess local,
            bool forceAll,
            out long size)
        {
            size = bundle.FileSize;
            if (forceAll)
            {
                return EDownloadPlanReason.Forced;
            }

            if (local == null)
            {
                return EDownloadPlanReason.Missing;
            }

            string fileName = bundle.GetFileName(style);
            if (!local.Exists(fileName))
            {
                return EDownloadPlanReason.Missing;
            }

            if (bundle.FileSize <= 0)
            {
                // 清单没记大小（旧产物）：无法判断是否完整，按需要下载处理。
                return EDownloadPlanReason.Missing;
            }

            FileAccessResult<long> actual = local.GetSize(fileName);
            if (!actual.Success)
            {
                return EDownloadPlanReason.Missing;
            }

            if (actual.Value == bundle.FileSize)
            {
                return (EDownloadPlanReason)(-1);
            }

            size = bundle.FileSize - actual.Value;
            if (size < 0)
            {
                size = bundle.FileSize;
            }

            return EDownloadPlanReason.SizeMismatch;
        }

        private static bool MatchesTags(string[] tags, string[] wanted)
        {
            if (wanted == null || wanted.Length == 0)
            {
                return true;
            }

            if (tags == null)
            {
                return false;
            }

            for (int i = 0; i < tags.Length; i++)
            {
                for (int j = 0; j < wanted.Length; j++)
                {
                    if (string.Equals(tags[i], wanted[j], StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
