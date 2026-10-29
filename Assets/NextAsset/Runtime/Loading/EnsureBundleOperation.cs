using NextAsset.AsyncOperation;

namespace NextAsset.Loading
{
    /// <summary>
    /// 包体预热操作：把一个资源所属的包（含依赖包）提前读进缓存，之后真正的加载不再等磁盘。
    /// 用于进战斗、进关卡前的预热，避免首帧卡顿；它不加载任何资源对象，只准备包体。
    /// </summary>
    public sealed class EnsureBundleOperation : AsyncOperationBase
    {
        private readonly ResourcePackage m_Package;
        private readonly string m_Address;

        public EnsureBundleOperation(ResourcePackage package, string address, int priority)
        {
            m_Package = package;
            m_Address = address ?? string.Empty;
            Priority = priority;
        }

        /// <summary>预热完成后为真：该地址所属的包与依赖包都已在缓存中。</summary>
        public bool IsReady { get; private set; }

        protected override void OnStart()
        {
            if (m_Package == null)
            {
                SetFailed("资源包为空");
                return;
            }

            if (!m_Package.TryResolveEntry(m_Address, out Manifest.AssetEntry entry, out Manifest.BundleEntry bundle, out string error))
            {
                SetFailed(error);
                return;
            }

            BundleLoader loader = m_Package.Cache.GetOrCreate(
                bundle.BundleName, bundle.GetFileName(m_Package.Manifest.OutputNameStyle));

            // 与加载路径共用同一个“先依赖、后自己”的顺序：预热完成后，正式加载应当一次命中。
            m_Package.RequestLoadWithDependencies(loader, entry, Priority, OnReady);
        }

        private void OnReady(BundleLoader loader, string error)
        {
            if (!string.IsNullOrEmpty(error))
            {
                SetFailed(error);
                return;
            }

            if (loader == null)
            {
                SetFailed("包加载器为空");
                return;
            }

            if (loader.IsFailed)
            {
                SetFailed(loader.Error);
                return;
            }

            IsReady = true;
            SetProgress(1f);
            SetSucceeded();
        }
    }
}
