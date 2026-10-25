using System;

namespace NextAsset.Download
{
    /// <summary>单次下载请求的状态：进行中、已完成、已失败。</summary>
    public enum EDownloadBackendStatus
    {
        Pending = 0,
        Completed = 1,
        Failed = 2,
    }

    /// <summary>
    /// 一次下载请求的观测结果：本次请求已收到的字节（从 <see cref="ServedFromOffset"/> 起的累计内容）、
    /// 服务端实际开始服务的偏移、整文件长度（未知为 -1）与失败描述。
    /// </summary>
    public readonly struct DownloadBackendProgress
    {
        public EDownloadBackendStatus Status { get; }

        /// <summary>从 <see cref="ServedFromOffset"/> 起的累计字节；进行中与失败时可能只是部分内容。</summary>
        public byte[] Data { get; }

        /// <summary>服务端实际开始服务的偏移：区间请求被支持时为请求起点，被忽略时为 0。</summary>
        public long ServedFromOffset { get; }

        /// <summary>整文件长度；未知为 -1。</summary>
        public long TotalLength { get; }

        /// <summary>
        /// 已落到目标文件的字节数（含此前重试已写入的部分）；仅流式后端会填，其余为 0。
        /// 流式下载的进度与校验以它为准，此时 <see cref="Data"/> 为空。
        /// </summary>
        public long ReceivedBytes { get; }

        public string Error { get; }

        public DownloadBackendProgress(
            EDownloadBackendStatus status,
            byte[] data,
            long servedFromOffset,
            long totalLength,
            string error,
            long receivedBytes = 0L)
        {
            Status = status;
            Data = data ?? Array.Empty<byte>();
            ServedFromOffset = servedFromOffset;
            TotalLength = totalLength;
            Error = error ?? string.Empty;
            ReceivedBytes = receivedBytes;
        }

        public static DownloadBackendProgress Pending(long servedFromOffset, long totalLength, byte[] data, long receivedBytes = 0L)
        {
            return new DownloadBackendProgress(
                EDownloadBackendStatus.Pending, data, servedFromOffset, totalLength, null, receivedBytes);
        }

        public static DownloadBackendProgress Completed(
            byte[] data, long servedFromOffset, long totalLength, long receivedBytes = 0L)
        {
            return new DownloadBackendProgress(
                EDownloadBackendStatus.Completed, data, servedFromOffset, totalLength, null, receivedBytes);
        }

        public static DownloadBackendProgress Failed(
            string error, long servedFromOffset, long totalLength, byte[] data, long receivedBytes = 0L)
        {
            return new DownloadBackendProgress(
                EDownloadBackendStatus.Failed, data, servedFromOffset, totalLength, error, receivedBytes);
        }
    }

    /// <summary>
    /// 下载后端接口：只包含发起请求、查询进度与取消；不暴露平台与网络类型。
    /// 查询返回的 <see cref="DownloadBackendProgress.Data"/> 是从服务端实际起点开始累计的字节，
    /// 因此任务既能在失败时保留已收到的部分，也能识别服务端忽略区间请求的整文件回落。
    /// </summary>
    public interface IDownloadBackend
    {
        bool TryStart(string url, long startOffset, out string requestId, out string error);

        bool TryQuery(string requestId, out DownloadBackendProgress progress, out string error);

        bool TryCancel(string requestId, out string error);
    }
}
