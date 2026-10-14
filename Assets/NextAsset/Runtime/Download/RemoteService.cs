using System;
using System.Text;
using NextAsset.AsyncOperation;

namespace NextAsset.Download
{
    /// <summary>远端地址拼接：按基础地址与包名派生版本、清单与包体三类地址。</summary>
    public sealed class RemoteService
    {
        public RemoteService(string baseUrl, string packageName)
        {
            BaseUrl = string.IsNullOrEmpty(baseUrl)
                ? throw new ArgumentException("基础地址不得为空", nameof(baseUrl))
                : baseUrl.TrimEnd('/');
            PackageName = string.IsNullOrEmpty(packageName)
                ? throw new ArgumentException("包名不得为空", nameof(packageName))
                : packageName;
        }

        public string BaseUrl { get; }

        public string PackageName { get; }

        public string GetVersionUrl()
        {
            return BaseUrl + "/" + PackageName + "/version";
        }

        public string GetManifestUrl(string version)
        {
            if (string.IsNullOrEmpty(version))
            {
                throw new ArgumentException("版本号不得为空", nameof(version));
            }

            return BaseUrl + "/" + PackageName + "/" + version + "/manifest";
        }

        public string GetBundleUrl(string bundleName)
        {
            if (string.IsNullOrEmpty(bundleName))
            {
                throw new ArgumentException("包名不得为空", nameof(bundleName));
            }

            return BaseUrl + "/" + bundleName;
        }
    }

    /// <summary>请求远端版本号的原语：把响应体解析为版本字符串，失败时给出失败结论。</summary>
    public sealed class RemoteVersionOperation : AsyncOperationBase
    {
        private readonly RemoteService m_Service;
        private readonly IDownloadBackend m_Backend;
        private string m_RequestId;

        public RemoteVersionOperation(RemoteService service, IDownloadBackend backend)
        {
            m_Service = service ?? throw new ArgumentNullException(nameof(service));
            m_Backend = backend ?? throw new ArgumentNullException(nameof(backend));
        }

        /// <summary>解析出的版本字符串；未成功时为空。</summary>
        public string Version { get; private set; } = string.Empty;

        /// <summary>开始请求；重复调用无副作用。</summary>
        public void Begin()
        {
            Start();
        }

        protected override void OnStart()
        {
            if (m_Backend.TryStart(m_Service.GetVersionUrl(), 0L, out string requestId, out string error))
            {
                m_RequestId = requestId;
                return;
            }

            SetFailed("发起版本请求失败：" + error);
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
                SetFailed("查询版本请求失败：" + queryError);
                return;
            }

            if (progress.Status == EDownloadBackendStatus.Failed)
            {
                m_RequestId = null;
                SetFailed("版本请求失败：" + progress.Error);
                return;
            }

            if (progress.Status != EDownloadBackendStatus.Completed)
            {
                SetProgress(0.5f);
                return;
            }

            m_RequestId = null;
            string version = Encoding.UTF8.GetString(progress.Data).Trim();
            if (version.Length == 0)
            {
                SetFailed("版本响应为空");
                return;
            }

            Version = version;
            SetProgress(1f);
            SetSucceeded();
        }

        protected override void OnUpdate()
        {
            Tick();
        }
    }
}
