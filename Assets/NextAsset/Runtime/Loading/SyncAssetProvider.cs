using System;
using NextAsset.Manifest;

namespace NextAsset.Loading
{
    /// <summary>
    /// 同步资源提供者：在 <see cref="ProviderBase.Provide"/> 内一次把「包体创建 + 资源读取」做完。
    /// 只支持本地来源；WebGL/小游戏或引擎不支持同步接口时立刻给出明确失败，而不是卡在加载中。
    /// </summary>
    internal sealed class SyncAssetProvider : ProviderBase
    {
        private readonly ELoadKind m_Kind;
        private readonly Type m_AssetType;
        private string m_AssetPath = string.Empty;

        public SyncAssetProvider(ResourcePackage package, string address, ELoadKind kind, Type assetType, int priority)
            : base(address, priority)
        {
            Package = package;
            m_Kind = kind;
            m_AssetType = assetType;
        }

        protected override void OnProvide()
        {
            if (RequirePackage())
            {
                return;
            }

            if (!Package.TryResolveEntry(Address, out AssetEntry entry, out BundleEntry bundle, out string error))
            {
                MarkFailed(error);
                return;
            }

            m_AssetPath = entry.AssetPath;
            Loader = Package.Cache.GetOrCreate(
                bundle.BundleName, bundle.GetFileName(Package.Manifest.OutputNameStyle));
            Loader.AddProvider(this);
            Loader.RefreshPriority();

            if (!Package.TryEnsureBundleImmediately(entry, bundle, Loader, out error))
            {
                MarkFailed(error);
                return;
            }

            if (!Package.Engine.TryResolveLoadName(Address, m_AssetPath, out string loadName))
            {
                MarkFailed("无法解析包内加载名: " + Address);
                return;
            }

            if (!(Package.Engine is ISyncAssetEngine engine))
            {
                MarkFailed("当前引擎不支持同步加载");
                return;
            }

            int priority = MaxHandlePriority;
            Request = m_Kind == ELoadKind.Asset
                ? engine.LoadAssetImmediate(Loader.BundleRequest, loadName, m_AssetType, priority)
                : m_Kind == ELoadKind.All
                    ? engine.LoadAllImmediate(Loader.BundleRequest, loadName, m_AssetType, priority)
                    : engine.LoadSubAssetsImmediate(Loader.BundleRequest, loadName, m_AssetType, priority);

            TryResolveRequest();
        }

        protected override void ApplyResult(IEngineRequest request)
        {
            for (int i = 0; i < Handles.Count; i++)
            {
                HandleBase handle = Handles[i];
                if (handle is AssetHandle asset)
                {
                    asset.Asset = request.Result;
                }
                else if (handle is SubAssetsHandle sub)
                {
                    sub.SubAssets = request.AllResults;
                }
                else if (handle is AllAssetsHandle all)
                {
                    all.AllAssets = request.AllResults;
                }
            }
        }
    }
}
