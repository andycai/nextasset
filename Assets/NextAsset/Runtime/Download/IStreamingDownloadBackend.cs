namespace NextAsset.Download
{
    /// <summary>
    /// 可选能力：把包体直接写进目标文件，过程中不把整包留在内存里。
    /// <para>
    /// 实现方必须支持「从 <paramref name="startOffset"/> 处继续追加」：任务在重试时不会重下已收到的字节，
    /// 而是要求后端从已落盘位置继续。查询进度仍走 <see cref="IDownloadBackend.TryQuery"/>，
    /// 此时 <see cref="DownloadBackendProgress.Data"/> 可以为空，进度以 <see cref="DownloadBackendProgress.ReceivedBytes"/> 为准。
    /// </para>
    /// <para>
    /// 未实现本接口的后端保持「整包读入内存」的旧语义，任务据此自动选择路径。
    /// </para>
    /// </summary>
    public interface IStreamingDownloadBackend : IDownloadBackend
    {
        /// <summary>
        /// 发起一次落盘下载。<paramref name="startOffset"/> 大于 0 时追加到既有文件末尾，
        /// 因此调用方必须先保证该文件已经有恰好这么多字节。
        /// </summary>
        bool TryStartToFile(
            string url,
            long startOffset,
            string destinationPath,
            out string requestId,
            out string error);
    }
}
