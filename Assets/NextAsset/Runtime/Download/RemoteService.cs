using System;
using System.Text;
using NextAsset.AsyncOperation;
using NextAsset.Manifest;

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

        /// <summary>版本记录地址：`{Base}/{包名}.version`，与构建产物的版本记录同名。</summary>
        public string GetVersionUrl()
        {
            return BaseUrl + "/" + PackageFileNaming.GetPackageVersionFileName(PackageName);
        }

        /// <summary>清单地址：`{Base}/{包名}_{版本}.bytes`，与构建产物的清单二进制同名。</summary>
        public string GetManifestUrl(string version)
        {
            if (string.IsNullOrEmpty(version))
            {
                throw new ArgumentException("版本号不得为空", nameof(version));
            }

            return BaseUrl + "/" + PackageFileNaming.GetManifestBinaryFileName(PackageName, version);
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

    /// <summary>
    /// 单次远端请求的公共骨架：发起、查询、失败传播与完成回调。
    /// 版本号与清单两个原语共用同一生命周期，差异只在地址与完成后的处理。
    /// </summary>
    public abstract class RemoteRequestOperation : AsyncOperationBase
    {
        private readonly IDownloadBackend m_Backend;
        private readonly string m_Label;
        private string m_RequestId;

        protected RemoteRequestOperation(IDownloadBackend backend, string label)
        {
            m_Backend = backend ?? throw new ArgumentNullException(nameof(backend));
            m_Label = label ?? string.Empty;
        }

        /// <summary>开始请求；重复调用无副作用。</summary>
        public void Begin()
        {
            Start();
        }

        /// <summary>请求地址，在发起时求值。</summary>
        protected abstract string BuildUrl();

        /// <summary>请求成功完成后消费响应体；由子类决定进度与成功或失败。</summary>
        protected abstract void OnCompleted(byte[] data);

        protected override void OnStart()
        {
            if (m_Backend.TryStart(BuildUrl(), 0L, out string requestId, out string error))
            {
                m_RequestId = requestId;
                return;
            }

            SetFailed(m_Label + "请求发起失败：" + error);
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
                SetFailed(m_Label + "请求查询失败：" + queryError);
                return;
            }

            if (progress.Status == EDownloadBackendStatus.Failed)
            {
                m_RequestId = null;
                SetFailed(m_Label + "请求失败：" + progress.Error);
                return;
            }

            if (progress.Status != EDownloadBackendStatus.Completed)
            {
                SetProgress(0.5f);
                return;
            }

            m_RequestId = null;
            OnCompleted(progress.Data);
        }

        protected override void OnUpdate()
        {
            Tick();
        }
    }

    /// <summary>请求远端版本号的原语：把响应体解析为版本字符串，失败时给出失败结论。</summary>
    public sealed class RemoteVersionOperation : RemoteRequestOperation
    {
        private readonly RemoteService m_Service;

        public RemoteVersionOperation(RemoteService service, IDownloadBackend backend)
            : base(backend, "版本")
        {
            m_Service = service ?? throw new ArgumentNullException(nameof(service));
        }

        /// <summary>解析出的版本字符串；未成功时为空。</summary>
        public string Version { get; private set; } = string.Empty;

        protected override string BuildUrl()
        {
            return m_Service.GetVersionUrl();
        }

        protected override void OnCompleted(byte[] data)
        {
            string version = Encoding.UTF8.GetString(data).Trim();
            if (version.Length == 0)
            {
                SetFailed("版本响应为空");
                return;
            }

            Version = version;
            SetProgress(1f);
            SetSucceeded();
        }
    }
}
