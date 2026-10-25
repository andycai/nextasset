using System;
using NextAsset.FileAccess;
using NextAsset.Manifest;

namespace NextAsset.Download
{
    /// <summary>更新清单原语：请求清单字节、解密、校验、解析并落地；任一步失败不写入清单文件。</summary>
    public sealed class UpdateManifestOperation : RemoteRequestOperation
    {
        /// <summary>清单在可写来源内的落地文件名：与远端、构建产物同名。</summary>
        public string ManifestFilePath => PackageFileNaming.GetManifestBinaryFileName(m_Service.PackageName, m_Version);

        private readonly RemoteService m_Service;
        private readonly string m_Version;
        private readonly IFileAccess m_Writable;
        private readonly IManifestDecryptor m_Decryptor;
        private readonly ManifestReadOptions m_Options;

        public UpdateManifestOperation(
            RemoteService service,
            string version,
            IDownloadBackend backend,
            IFileAccess writable,
            IManifestDecryptor decryptor = null,
            ManifestReadOptions options = null,
            int maxRetries = DefaultMaxRetries,
            double[] backoffSeconds = null,
            double stallTimeoutSeconds = 30.0,
            Func<double> timeProvider = null)
            : base(backend, "清单", maxRetries, backoffSeconds, stallTimeoutSeconds, timeProvider)
        {
            m_Service = service ?? throw new ArgumentNullException(nameof(service));
            m_Version = string.IsNullOrEmpty(version) ? throw new ArgumentException("版本号不得为空", nameof(version)) : version;
            m_Writable = writable ?? throw new ArgumentNullException(nameof(writable));
            m_Decryptor = decryptor;
            m_Options = options;
        }

        /// <summary>解析成功后的清单对象；失败时保持为 null。</summary>
        public PackageManifest Manifest { get; private set; }

        protected override string BuildUrl()
        {
            return m_Service.GetManifestUrl(m_Version);
        }

        protected override void OnCompleted(byte[] data)
        {
            if (!ManifestDeserializer.TryRead(data, BuildReadOptions(), out PackageManifest manifest, out string readError))
            {
                SetFailed(readError);
                return;
            }

            FileAccessResult write = m_Writable.WriteAllBytes(ManifestFilePath, data);
            if (!write.Success)
            {
                SetFailed("清单落地失败：" + write.Error);
                return;
            }

            Manifest = manifest;
            SetProgress(1f);
            SetSucceeded();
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
