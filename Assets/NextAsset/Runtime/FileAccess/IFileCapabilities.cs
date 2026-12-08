namespace NextAsset.FileAccess
{
    /// <summary>
    /// 可选能力：把来源内的相对路径解析为真实文件系统路径。
    /// 底层就是本机文件系统的来源实现了它：`FileAccessBase` 统一实现（沙盒、内置、编辑器本地），
    /// 平台桥接来源不实现，调用方据此回落到「读入内存再写盘」或「读字节交给引擎」。
    /// </summary>
    public interface IPhysicalPathProvider
    {
        /// <summary>解析成功时返回可直接交给本机 API（如 DownloadHandlerFile）的绝对路径。</summary>
        bool TryGetPhysicalPath(string path, out string fullPath, out string error);
    }

    /// <summary>
    /// 可选能力：来源在读取时自己解密。这样的来源不能把物理路径交出去——
    /// 路径会绕过解密，把密文直接喂给引擎。
    /// </summary>
    public interface ISelfDecryptingSource
    {
        /// <summary>为真时，读路径与物理路径拿到的内容不同，后者是密文。</summary>
        bool DecryptsOnRead { get; }
    }

    /// <summary>
    /// 可选能力：在同一来源内移动/改名文件。
    /// 下载用它把校验通过的临时文件原子地换到目标位置；未实现时回落到「读临时文件再写目标」。
    /// </summary>
    public interface IFileMover
    {
        FileAccessResult Move(string sourcePath, string destinationPath);
    }
}
