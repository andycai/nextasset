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

        /// <summary>
        /// 期望的清单哈希（构建产物 `<包名>_<版本>.hash` 的内容，即清单二进制的 CRC32）。
        /// 非空时会在落地前比对：只靠清单尾部自带的 CRC32 不足以发现整份清单被替换，
        /// 因为任何人都能对替换后的内容重算 CRC。
        /// </summary>
        public string ExpectedHash { get; set; }

        /// <summary>实际收到的清单哈希（小写十六进制）；未计算时为空。</summary>
        public string ActualHash { get; private set; } = string.Empty;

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
            return m_Service.GetManifestUrl(m_Version, Attempt);
        }

        protected override void OnCompleted(byte[] data)
        {
            ActualHash = string.Empty;
            ManifestReadOptions options = BuildReadOptions();

            // 清单可能被加密：哈希与解析都针对明文，远端 `.hash` 也是按明文载荷算的。
            byte[] plain = data;
            if (options.Decrypt)
            {
                string decryptError = null;
                if (options.Decryptor == null
                    || !options.Decryptor.TryDecrypt(data, options.PackageName, out plain, out decryptError)
                    || plain == null)
                {
                    ScheduleRetry("解密失败：" + (decryptError ?? "解密器未返回明文"));
                    return;
                }
            }

            if (!ManifestHash.TryCompute(plain, out string payloadHash, out string hashError))
            {
                // 连「载荷 + 尾部 CRC」都解不开：这份内容不可能是可用的清单，换地址重试。
                ScheduleRetry("清单封装不可解析：" + hashError);
                return;
            }

            ActualHash = payloadHash;
            if (!string.IsNullOrEmpty(ExpectedHash)
                && !string.Equals(ActualHash, ExpectedHash.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                // 哈希不符时连解析都不做：内容不可信的清单没有解析价值，更不该落地；换下一条地址再试。
                ScheduleRetry("清单哈希不符：期望 " + ExpectedHash + "，实际 " + ActualHash);
                return;
            }

            if (!ManifestDeserializer.TryRead(data, options, out PackageManifest manifest, out string readError))
            {
                // 解析失败同样可能是主站给了另一份坏内容，换地址重试；换完仍坏才判失败。
                ScheduleRetry(readError);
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
