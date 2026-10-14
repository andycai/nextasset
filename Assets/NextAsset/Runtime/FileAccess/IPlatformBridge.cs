namespace NextAsset.FileAccess
{
    /// <summary>
    /// 平台桥接接口：平台原生能力的窄抽象，由平台适配切片实现。
    /// 本接口不暴露任何平台类型，因此无平台定义时工程仍可编译。
    /// </summary>
    public interface IPlatformBridge
    {
        bool Exists(string path);

        bool TryReadAllBytes(string path, out byte[] data, out string error);

        bool TryWriteAllBytes(string path, byte[] data, out string error);

        bool TryDelete(string path, out string error);

        bool TryListFiles(string path, out string[] files, out string error);

        bool TryGetSize(string path, out long size, out string error);

        bool TryStartRequest(string url, out string requestId, out string error);

        bool TryGetRequestProgress(string requestId, out float progress, out string error);

        bool TryCancelRequest(string requestId, out string error);
    }

    /// <summary>默认桥接：未启用任何平台条件编译时使用，全部能力返回不可用结论。</summary>
    public sealed class UnavailablePlatformBridge : IPlatformBridge
    {
        public const string UnavailableError = "平台桥接未启用，能力不可用";

        public bool Exists(string path)
        {
            return false;
        }

        public bool TryReadAllBytes(string path, out byte[] data, out string error)
        {
            data = null;
            error = UnavailableError;
            return false;
        }

        public bool TryWriteAllBytes(string path, byte[] data, out string error)
        {
            error = UnavailableError;
            return false;
        }

        public bool TryDelete(string path, out string error)
        {
            error = UnavailableError;
            return false;
        }

        public bool TryListFiles(string path, out string[] files, out string error)
        {
            files = null;
            error = UnavailableError;
            return false;
        }

        public bool TryGetSize(string path, out long size, out string error)
        {
            size = 0;
            error = UnavailableError;
            return false;
        }

        public bool TryStartRequest(string url, out string requestId, out string error)
        {
            requestId = null;
            error = UnavailableError;
            return false;
        }

        public bool TryGetRequestProgress(string requestId, out float progress, out string error)
        {
            progress = 0f;
            error = UnavailableError;
            return false;
        }

        public bool TryCancelRequest(string requestId, out string error)
        {
            error = UnavailableError;
            return false;
        }
    }
}
