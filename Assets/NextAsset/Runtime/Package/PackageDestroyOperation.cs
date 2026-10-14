using NextAsset.AsyncOperation;

namespace NextAsset.Loading
{
    /// <summary>销毁异步操作：释放指定包的全部提供者与包加载器，不影响其他包。</summary>
    public sealed class PackageDestroyOperation : AsyncOperationBase
    {
        private readonly string m_PackageName;

        public PackageDestroyOperation(string packageName)
        {
            m_PackageName = packageName ?? string.Empty;
        }

        /// <summary>目标包此前是否存在；不存在的包按成功处理但不做任何释放。</summary>
        public bool Destroyed { get; private set; }

        protected override void OnStart()
        {
            Destroyed = NextAssetSystem.DestroyPackage(m_PackageName);
            SetSucceeded();
        }
    }
}
