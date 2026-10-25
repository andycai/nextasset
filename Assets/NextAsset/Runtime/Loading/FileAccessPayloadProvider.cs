using NextAsset.FileAccess;

namespace NextAsset.Loading
{
    /// <summary>
    /// 本地来源的字节供给：包体来自内置目录或沙盒，同步读取即可。
    /// 它是 <see cref="IBundlePayloadProvider"/> 的「第一次轮询就完成」特例，
    /// 让加载器只有一条取字节的路径，不需要为同步来源保留分支。
    /// </summary>
    public sealed class FileAccessPayloadProvider : IBundlePayloadProvider
    {
        private readonly IFileAccess m_ReadOnly;
        private readonly IFileAccess m_Writable;

        public FileAccessPayloadProvider(IFileAccess readOnly, IFileAccess writable)
        {
            m_ReadOnly = readOnly;
            m_Writable = writable;
        }

        public object BeginFetch(string fileName)
        {
            return new Fetch { FileName = fileName };
        }

        public EPayloadFetchStatus TryTake(object handle, out byte[] payload, out string error)
        {
            payload = null;
            error = string.Empty;
            if (!(handle is Fetch fetch))
            {
                error = "无效的读取句柄";
                return EPayloadFetchStatus.Failed;
            }

            if (fetch.Done)
            {
                payload = fetch.Payload;
                error = fetch.Error;
                return fetch.Succeeded ? EPayloadFetchStatus.Succeeded : EPayloadFetchStatus.Failed;
            }

            fetch.Done = true;

            // 可写来源优先：同名的已下载包体应当覆盖随包内置的旧包。
            if (m_Writable != null)
            {
                FileAccessResult<byte[]> writable = m_Writable.ReadAllBytes(fetch.FileName);
                if (writable.Success && writable.Value != null)
                {
                    fetch.Payload = writable.Value;
                    fetch.Succeeded = true;
                    payload = fetch.Payload;
                    return EPayloadFetchStatus.Succeeded;
                }
            }

            if (m_ReadOnly != null)
            {
                FileAccessResult<byte[]> readOnly = m_ReadOnly.ReadAllBytes(fetch.FileName);
                if (readOnly.Success && readOnly.Value != null)
                {
                    fetch.Payload = readOnly.Value;
                    fetch.Succeeded = true;
                    payload = fetch.Payload;
                    return EPayloadFetchStatus.Succeeded;
                }
            }

            fetch.Succeeded = false;
            fetch.Error = "包体不存在: " + fetch.FileName;
            error = fetch.Error;
            return EPayloadFetchStatus.Failed;
        }

        public void Abandon(object handle)
        {
            // 同步读取没有底层资源需要释放。
        }

        private sealed class Fetch
        {
            public string FileName;
            public byte[] Payload;
            public bool Done;
            public bool Succeeded;
            public string Error = string.Empty;
        }
    }
}
