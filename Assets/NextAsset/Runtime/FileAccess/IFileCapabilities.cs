namespace NextAsset.FileAccess
{
    /// <summary>
    /// 可选能力：把来源内的相对路径解析为真实文件系统路径。
    /// 只由「底层就是本机文件系统」的来源实现（沙盒）；内置与平台来源不实现，
    /// 调用方据此回落到「读入内存再写盘」的路径。
    /// </summary>
    public interface IPhysicalPathProvider
    {
        /// <summary>解析成功时返回可直接交给本机 API（如 DownloadHandlerFile）的绝对路径。</summary>
        bool TryGetPhysicalPath(string path, out string fullPath, out string error);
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
