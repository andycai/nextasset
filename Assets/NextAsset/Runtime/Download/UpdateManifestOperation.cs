using System;
using NextAsset.AsyncOperation;
using NextAsset.FileAccess;
using NextAsset.Manifest;

namespace NextAsset.Download
{
    /// <summary>更新清单原语：请求清单字节、解密、校验、解析并落地；任一步失败不写入清单文件。</summary>
    public sealed class UpdateManifestOperation : AsyncOperationBase
    {
        /// <summary>清单在可写来源内的落地路径。</summary>
        public const string ManifestFilePath = "manifest";

        private readonly RemoteService m_Service;
        private readonly string m_Version;
        private readonly IDownloadBackend m_Backend;
        private readonly IFileAccess m_Writable;
        private readonly IManifestDecryptor m_Decryptor;
        private readonly ManifestReadOptions m_Options;
        private string m_RequestId;

        public UpdateManifestOperation(
            RemoteService service,
            string version,
            IDownloadBackend backend,
            IFileAccess writable,
            IManifestDecryptor decryptor = null,
            ManifestReadOptions options = null)
        {
            m_Service = service ?? throw new ArgumentNullException(nameof(service));
            m_Version = string.IsNullOrEmpty(version) ? throw new ArgumentException("版本号不得为空", nameof(version)) : version;
            m_Backend = backend ?? throw new ArgumentNullException(nameof(backend));
            m_Writable = writable ?? throw new ArgumentNullException(nameof(writable));
            m_Decryptor = decryptor;
            m_Options = options;
        }

        /// <summary>解析成功后的清单对象；失败时保持为 null。</summary>
        public PackageManifest Manifest { get; private set; }

        /// <summary>开始请求；重复调用无副作用。</summary>
        public void Begin()
        {
            Start();
        }

        protected override void OnStart()
        {
            if (m_Backend.TryStart(m_Service.GetManifestUrl(m_Version), 0L, out string requestId, out string error))
            {
                m_RequestId = requestId;
                return;
            }

            SetFailed("发起清单请求失败：" + error);
        }

        public void Tick()
        {
            if (IsDone || m_RequestId == null)
            {
                return;
            }

            if (!m_Backend.TryQuery(m_RequestId, out DownloadBackendProgress progress, out string queryError))
            {
                m_RequestId = null;
                SetFailed("查询清单请求失败：" + queryError);
                return;
            }

            if (progress.Status == EDownloadBackendStatus.Failed)
            {
                m_RequestId = null;
                SetFailed("清单请求失败：" + progress.Error);
                return;
            }

            if (progress.Status != EDownloadBackendStatus.Completed)
            {
                SetProgress(0.5f);
                return;
            }

            m_RequestId = null;
            if (!ManifestDeserializer.TryRead(progress.Data, BuildReadOptions(), out PackageManifest manifest, out string readError))
            {
                SetFailed(readError);
                return;
            }

            FileAccessResult write = m_Writable.WriteAllBytes(ManifestFilePath, progress.Data);
            if (!write.Success)
            {
                SetFailed("清单落地失败：" + write.Error);
                return;
            }

            Manifest = manifest;
            SetProgress(1f);
            SetSucceeded();
        }

        protected override void OnUpdate()
        {
            Tick();
        }

        private ManifestReadOptions BuildReadOptions()
        {
            ManifestReadOptions source = m_Options ?? ManifestReadOptions.Default;
            var options = new ManifestReadOptions
            {
                VerifyIntegrity = source.VerifyIntegrity,
                Decrypt = source.Decrypt,
                Decryptor = source.Decryptor,
                PackageName = m_Service.PackageName,
            };

            if (m_Decryptor != null)
            {
                options.Decrypt = true;
                options.Decryptor = m_Decryptor;
            }

            return options;
        }
    }
}
