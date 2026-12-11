using System.Text;
using NextAsset.AsyncOperation;
using NextAsset.Manifest;

namespace NextAsset.Download
{
    /// <summary>
    /// 请求远端包哈希：`{包名}_{版本}.hash` 只有一行 CRC32。
    /// 它的用途是给 <see cref="UpdateManifestOperation.ExpectedHash"/> 提供期望值——
    /// 清单自带的尾部 CRC 只能发现传输损坏，发现不了整份清单被替换（替换者可以重算 CRC）。
    /// </summary>
    public sealed class RemotePackageHashOperation : RemoteRequestOperation
    {
        private readonly RemoteService m_Service;
        private readonly string m_Version;

        public RemotePackageHashOperation(
            RemoteService service,
            string version,
            IDownloadBackend backend,
            int maxRetries = DefaultMaxRetries,
            double[] backoffSeconds = null,
            double stallTimeoutSeconds = 30.0,
            System.Func<double> timeProvider = null)
            : base(backend, "包哈希", maxRetries, backoffSeconds, stallTimeoutSeconds, timeProvider)
        {
            m_Service = service ?? throw new System.ArgumentNullException(nameof(service));
            m_Version = string.IsNullOrEmpty(version)
                ? throw new System.ArgumentException("版本号不得为空", nameof(version))
                : version;
        }

        /// <summary>解析出的哈希（小写十六进制）；未成功时为空。</summary>
        public string Hash { get; private set; } = string.Empty;

        /// <summary>开始请求；与其它远端原语一致，由调用方或全局驱动推进。</summary>
        public void Begin()
        {
            Start();
        }

        protected override string BuildUrl()
        {
            return m_Service.GetPackageHashUrl(m_Version, Attempt);
        }

        protected override void OnCompleted(byte[] data)
        {
            string hash = Encoding.UTF8.GetString(data).Trim().ToLowerInvariant();
            if (hash.Length == 0)
            {
                ScheduleRetry("包哈希响应为空");
                return;
            }

            if (!IsHex(hash))
            {
                ScheduleRetry("包哈希格式不合法：" + hash);
                return;
            }

            Hash = hash;
            SetProgress(1f);
            SetSucceeded();
        }

        private static bool IsHex(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!hex)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
