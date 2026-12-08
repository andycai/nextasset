using NextAsset.FileAccess;

namespace NextAsset.Loading
{
    /// <summary>
    /// 本地来源的字节供给：包体来自内置目录或沙盒，同步读取即可。
    /// 它是 <see cref="IBundlePayloadProvider"/> 的「第一次轮询就完成」特例，
    /// 让加载器只有一条取字节的路径，不需要为同步来源保留分支。
    /// <para>
    /// 它同时实现 <see cref="IDirectPathPayloadProvider"/>：本地来源可以只给路径，
    /// 让引擎自己把包体映射进来，省掉整包读进托管数组的那一步。
    /// </para>
    /// </summary>
    public sealed class FileAccessPayloadProvider : IBundlePayloadProvider, IDirectPathPayloadProvider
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

        /// <summary>
        /// 交出包体的物理路径；来源自己会在读时解密时一律拒绝——路径给出去的是密文，
        /// 引擎打不开，且失败信息会指向「包体损坏」而不是「没解密」。
        /// </summary>
        public bool TryGetPhysicalPath(string fileName, out string physicalPath)
        {
            // 与 TryTake 的取值顺序一致：同名的已下载包体必须盖住随包内置的那一份。
            return TryResolveFrom(m_Writable, fileName, out physicalPath)
                || TryResolveFrom(m_ReadOnly, fileName, out physicalPath);
        }

        private static bool TryResolveFrom(IFileAccess access, string fileName, out string physicalPath)
        {
            physicalPath = null;
            return access is IPhysicalPathProvider paths
                && !(access is ISelfDecryptingSource self && self.DecryptsOnRead)
                && access.Exists(fileName)
                && paths.TryGetPhysicalPath(fileName, out physicalPath, out _)
                && !string.IsNullOrEmpty(physicalPath);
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
