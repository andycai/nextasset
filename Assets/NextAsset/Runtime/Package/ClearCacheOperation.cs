using System;
using System.Collections.Generic;
using NextAsset.AsyncOperation;
using NextAsset.FileAccess;
using NextAsset.Manifest;

namespace NextAsset.Loading
{
    /// <summary>清理范围：只清内存缓存、只清磁盘缓存，或两者都清。</summary>
    public enum ECacheClearScope
    {
        Memory = 0,
        Disk = 1,
        MemoryAndDisk = 2,
    }

    /// <summary>
    /// 清理筛选：按标签或寻址键限定要清理的范围；两个都给时取并集，都为空表示全部。
    /// <para>
    /// 筛选只收窄范围，不放宽安全边界：内存侧只释放引用计数为零的包体，磁盘侧只删尚未加载进内存的文件。
    /// 与「清理旧版本残留」不同，命中的文件即使仍被当前清单引用也会被删——那是调用方明确要求的
    /// 「下次加载重新读盘」；下次加载失败时按缺失包体报错，而不是静默用旧内容。
    /// 清单里找不到的地址或标签不产生任何效果——它们本来就不占缓存。
    /// </para>
    /// </summary>
    public sealed class CacheClearFilter
    {
        public CacheClearFilter(string[] tags = null, string[] addresses = null)
        {
            Tags = tags ?? Array.Empty<string>();
            Addresses = addresses ?? Array.Empty<string>();
        }

        /// <summary>按标签筛选；空数组表示不按标签筛选。</summary>
        public string[] Tags { get; }

        /// <summary>按寻址键筛选；空数组表示不按地址筛选。</summary>
        public string[] Addresses { get; }

        /// <summary>两个维度都为空：清理全部。</summary>
        public bool IsEmpty => Tags.Length == 0 && Addresses.Length == 0;

        public static CacheClearFilter ByTags(params string[] tags)
        {
            return new CacheClearFilter(tags);
        }

        public static CacheClearFilter ByAddresses(params string[] addresses)
        {
            return new CacheClearFilter(null, addresses);
        }
    }

    /// <summary>
    /// 清理缓存：释放包体与已加载资源，并按需删除磁盘上的包体文件。
    /// <para>
    /// 只删除「当前清单不再引用」的文件：正在使用的包体被删掉会让下一次加载直接失败，
    /// 这不是清理而是破坏。旧版本残留的包体正是靠这条规则回收。
    /// </para>
    /// </summary>
    public sealed class ClearCacheOperation : AsyncOperationBase
    {
        private readonly ResourcePackage m_Package;
        private readonly ECacheClearScope m_Scope;
        private readonly CacheClearFilter m_Filter;

        /// <param name="filter">清理筛选；null 或空筛选表示清理全部。</param>
        public ClearCacheOperation(ResourcePackage package, ECacheClearScope scope, CacheClearFilter filter = null)
        {
            m_Package = package;
            m_Scope = scope;
            m_Filter = filter;
            Priority = Utility.NextAssetSettings.CriticalPriority;
        }

        /// <summary>被删除的文件数。</summary>
        public int DeletedFiles { get; private set; }

        /// <summary>被回收的包加载器数。</summary>
        public int ReleasedBundles { get; private set; }

        /// <summary>删除失败的文件与原因；为空表示全部成功。</summary>
        public IReadOnlyList<string> Failures => m_Failures;

        private readonly List<string> m_Failures = new List<string>();

        protected override void OnStart()
        {
            if (m_Package == null)
            {
                SetFailed("资源包为空");
                return;
            }

            SetProgress(0.1f);
            bool filtered = m_Filter != null && !m_Filter.IsEmpty;
            HashSet<string> targetFiles = filtered ? ResolveTargetFiles() : null;
            if (m_Scope == ECacheClearScope.Memory || m_Scope == ECacheClearScope.MemoryAndDisk)
            {
                ReleasedBundles = filtered
                    ? m_Package.ReleaseBundles(ToBundleNames(targetFiles))
                    : m_Package.ReleaseAllBundles();
            }

            SetProgress(0.5f);
            if (m_Scope == ECacheClearScope.Disk || m_Scope == ECacheClearScope.MemoryAndDisk)
            {
                if (filtered)
                {
                    DeleteFiles(targetFiles);
                }
                else
                {
                    DeleteStaleFiles();
                }
            }

            SetProgress(1f);
            if (m_Failures.Count > 0)
            {
                // 部分失败不算成功：调用方需要知道磁盘没清干净，否则「清理后仍占空间」无从解释。
                SetFailed("部分文件删除失败：" + string.Join("；", m_Failures));
                return;
            }

            SetSucceeded();
        }

        /// <summary>取路径的最后一段；来源返回的可能是绝对路径。</summary>
        private static string FileNameOf(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            string normalized = Utility.PathUtility.Normalize(path);
            int slash = normalized.LastIndexOf('/');
            return slash >= 0 ? normalized.Substring(slash + 1) : normalized;
        }

        /// <summary>
        /// 把筛选解析成清单里的包体文件名：标签按包体匹配，地址按清单的寻址索引匹配。
        /// 同一个包体被多路命中只保留一份。
        /// </summary>
        private HashSet<string> ResolveTargetFiles()
        {
            var files = new HashSet<string>(StringComparer.Ordinal);
            PackageManifest manifest = m_Package.Manifest;
            if (manifest == null)
            {
                return files;
            }

            var bundles = manifest.Bundles;
            string[] tags = m_Filter.Tags;
            if (tags.Length > 0)
            {
                for (int i = 0; i < bundles.Count; i++)
                {
                    BundleEntry bundle = bundles[i];
                    if (bundle != null && MatchesAnyTag(bundle, tags))
                    {
                        files.Add(bundle.GetFileName(manifest.OutputNameStyle));
                    }
                }
            }

            string[] addresses = m_Filter.Addresses;
            for (int i = 0; i < addresses.Length; i++)
            {
                if (string.IsNullOrEmpty(addresses[i]) || !manifest.TryGetAsset(addresses[i], out AssetEntry entry) || entry == null)
                {
                    continue;
                }

                if (entry.BundleIndex >= 0 && entry.BundleIndex < bundles.Count && bundles[entry.BundleIndex] != null)
                {
                    files.Add(bundles[entry.BundleIndex].GetFileName(manifest.OutputNameStyle));
                }
            }

            return files;
        }

        /// <summary>磁盘文件名 → 逻辑包名：内存侧的加载器按包名寻址，不按落盘文件名。</summary>
        private HashSet<string> ToBundleNames(HashSet<string> fileNames)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            PackageManifest manifest = m_Package.Manifest;
            if (manifest == null)
            {
                return names;
            }

            var bundles = manifest.Bundles;
            for (int i = 0; i < bundles.Count; i++)
            {
                BundleEntry bundle = bundles[i];
                if (bundle != null && fileNames.Contains(bundle.GetFileName(manifest.OutputNameStyle)))
                {
                    names.Add(bundle.BundleName);
                }
            }

            return names;
        }

        private static bool MatchesAnyTag(BundleEntry bundle, string[] tags)
        {
            IReadOnlyList<string> bundleTags = bundle.Tags;
            for (int i = 0; i < tags.Length; i++)
            {
                if (string.IsNullOrEmpty(tags[i]))
                {
                    continue;
                }

                for (int t = 0; t < bundleTags.Count; t++)
                {
                    if (string.Equals(bundleTags[t], tags[i], StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>只删筛选命中的文件；已加载进内存的包体跳过，避免把正在使用的包体从脚下抽走。</summary>
        private void DeleteFiles(HashSet<string> targetFiles)
        {
            IFileAccess writable = m_Package.Cache.Writable;
            if (writable == null || targetFiles.Count == 0)
            {
                return;
            }

            HashSet<string> loaded = m_Package.LoadedBundleFileNames();
            foreach (string name in targetFiles)
            {
                if (loaded.Contains(name))
                {
                    continue;
                }

                FileAccessResult delete = writable.Delete(name);
                if (delete.Success)
                {
                    DeletedFiles++;
                }
                else
                {
                    m_Failures.Add(name + "：" + delete.Error);
                }
            }
        }

        private void DeleteStaleFiles()
        {
            IFileAccess writable = m_Package.Cache.Writable;
            if (writable == null)
            {
                return;
            }

            IReadOnlyList<string> files = writable.ListFiles(string.Empty);
            if (files == null || files.Count == 0)
            {
                return;
            }

            HashSet<string> inUse = m_Package.InUseFileNames();
            for (int i = 0; i < files.Count; i++)
            {
                string full = files[i];
                string name = FileNameOf(full);
                if (string.IsNullOrEmpty(name) || inUse.Contains(name))
                {
                    continue;
                }

                FileAccessResult delete = writable.Delete(name);
                if (delete.Success)
                {
                    DeletedFiles++;
                }
                else
                {
                    m_Failures.Add(name + "：" + delete.Error);
                }
            }
        }
    }
}
