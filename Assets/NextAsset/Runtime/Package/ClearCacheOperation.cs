using System.Collections.Generic;
using NextAsset.AsyncOperation;
using NextAsset.FileAccess;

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

        public ClearCacheOperation(ResourcePackage package, ECacheClearScope scope)
        {
            m_Package = package;
            m_Scope = scope;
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
            if (m_Scope == ECacheClearScope.Memory || m_Scope == ECacheClearScope.MemoryAndDisk)
            {
                ReleasedBundles = m_Package.ReleaseAllBundles();
            }

            SetProgress(0.5f);
            if (m_Scope == ECacheClearScope.Disk || m_Scope == ECacheClearScope.MemoryAndDisk)
            {
                DeleteStaleFiles();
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
