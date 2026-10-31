namespace NextAsset.FileAccess
{
    /// <summary>运行模式：编辑器模拟、离线、联机。</summary>
    public enum EFileAccessMode
    {
        EditorSimulation = 0,
        Offline = 1,
        Online = 2,
    }

    /// <summary>一次装配结果：只读来源与可写来源（离线模式无网络与下载，可写来源为空）。</summary>
    public sealed class FileAccessSet
    {
        public IFileAccess ReadOnly { get; }

        public IFileAccess Writable { get; }

        public FileAccessSet(IFileAccess readOnly, IFileAccess writable)
        {
            ReadOnly = readOnly;
            Writable = writable;
        }
    }

    /// <summary>
    /// 按运行模式装配来源组合：编辑器模拟使用编辑器来源；离线使用内置来源；
    /// 联机使用内置来源加沙盒来源，平台运行时用平台来源替换沙盒来源。
    /// <para>包体解密不经过来源：来源只负责取字节，解密统一发生在加载器的读取入口。</para>
    /// </summary>
    public static class FileAccessFactory
    {
        public static FileAccessSet Create(
            EFileAccessMode mode,
            string packageName,
            IPlatformBridge platformBridge = null,
            IBundleDecryptor decryptor = null)
        {
            string builtinRoot = FileRootResolver.ResolveBuiltinRoot(packageName);
            string sandboxRoot = FileRootResolver.ResolveSandboxRoot(packageName);

            switch (mode)
            {
                case EFileAccessMode.EditorSimulation:
                    return new FileAccessSet(
                        new EditorFileAccess(),
                        CreateWritable(sandboxRoot, packageName, null, decryptor));

                case EFileAccessMode.Offline:
                    return new FileAccessSet(new BuiltinFileAccess(builtinRoot), null);

                default:
                    return new FileAccessSet(
                        new BuiltinFileAccess(builtinRoot),
                        CreateWritable(sandboxRoot, packageName, platformBridge, decryptor));
            }
        }

        private static IFileAccess CreateWritable(
            string sandboxRoot,
            string packageName,
            IPlatformBridge platformBridge,
            IBundleDecryptor decryptor)
        {
            if (platformBridge != null)
            {
                return new PlatformFileAccess(platformBridge, packageName);
            }

            // 包体解密不在这里挂载：所有来源的字节都在 BundleCache.TryReadPayload 的单一入口解密，
            // 挂两处会导致沙盒来源被解密两次。
            return new SandboxFileAccess(sandboxRoot, packageName);
        }
    }
}
