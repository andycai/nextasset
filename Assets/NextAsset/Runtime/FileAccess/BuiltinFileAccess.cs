namespace NextAsset.FileAccess
{
    /// <summary>内置只读来源：从随包只读目录读取；写入与删除一律返回失败且不产生副作用。</summary>
    public sealed class BuiltinFileAccess : FileAccessBase
    {
        private readonly string m_RootPath;

        public BuiltinFileAccess(string rootPath)
        {
            m_RootPath = rootPath;
        }

        /// <summary>基类列举根目录时需要物理根路径。</summary>
        protected override string RootPath => m_RootPath;

        protected override bool TryResolve(string path, out string resolved, out string error)
        {
            return TryResolveUnderRoot(m_RootPath, path, out resolved, out error);
        }
    }
}
