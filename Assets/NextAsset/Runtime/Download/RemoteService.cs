using System;
using System.Collections.Generic;
using System.Text;
using NextAsset.AsyncOperation;
using NextAsset.Manifest;

namespace NextAsset.Download
{
    /// <summary>
    /// 远端地址拼接：按基础地址与包名派生版本、清单与包体三类地址。
    /// 可以给出一组有序地址（主地址在前），请求按尝试次数轮转：第 0 次用主地址，第 1 次用第二地址，以此类推。
    /// </summary>
    public sealed class RemoteService
    {
        private readonly string[] m_BaseUrls;

        public RemoteService(string baseUrl, string packageName)
            : this(baseUrl == null ? null : new[] { baseUrl }, packageName)
        {
        }

        public RemoteService(string[] baseUrls, string packageName)
        {
            if (baseUrls == null || baseUrls.Length == 0)
            {
                throw new ArgumentException("基础地址不得为空", nameof(baseUrls));
            }

            var urls = new string[baseUrls.Length];
            for (int i = 0; i < baseUrls.Length; i++)
            {
                if (string.IsNullOrEmpty(baseUrls[i]))
                {
                    throw new ArgumentException("基础地址不得为空", nameof(baseUrls));
                }

                urls[i] = baseUrls[i].TrimEnd('/');
            }

            m_BaseUrls = urls;
            PackageName = string.IsNullOrEmpty(packageName)
                ? throw new ArgumentException("包名不得为空", nameof(packageName))
                : packageName;
        }

        /// <summary>主地址（首个地址）。</summary>
        public string BaseUrl => m_BaseUrls[0];

        /// <summary>全部有序地址，主地址在下标 0。</summary>
        public IReadOnlyList<string> BaseUrls => m_BaseUrls;

        public string PackageName { get; }

        /// <summary>按尝试次数取地址：超出地址数时从主地址重新开始轮转。</summary>
        public string GetBaseUrl(int attempt)
        {
            if (m_BaseUrls.Length == 1)
            {
                return m_BaseUrls[0];
            }

            int index = attempt < 0 ? 0 : attempt % m_BaseUrls.Length;
            return m_BaseUrls[index];
        }

        /// <summary>版本记录地址：`{Base}/{包名}.version`，与构建产物的版本记录同名。</summary>
        public string GetVersionUrl(int attempt = 0)
        {
            return GetBaseUrl(attempt) + "/" + PackageFileNaming.GetPackageVersionFileName(PackageName);
        }

        /// <summary>清单地址：`{Base}/{包名}_{版本}.bytes`，与构建产物的清单二进制同名。</summary>
        public string GetManifestUrl(string version, int attempt = 0)
        {
            if (string.IsNullOrEmpty(version))
            {
                throw new ArgumentException("版本号不得为空", nameof(version));
            }

            return GetBaseUrl(attempt) + "/" + PackageFileNaming.GetManifestBinaryFileName(PackageName, version);
        }

        /// <summary>包哈希地址：`{Base}/{包名}_{版本}.hash`，内容是清单二进制的 CRC32。</summary>
        public string GetPackageHashUrl(string version, int attempt = 0)
        {
            if (string.IsNullOrEmpty(version))
            {
                throw new ArgumentException("版本号不得为空", nameof(version));
            }

            return GetBaseUrl(attempt) + "/" + PackageFileNaming.GetPackageHashFileName(PackageName, version);
        }

        public string GetBundleUrl(string bundleName, int attempt = 0)
        {
            if (string.IsNullOrEmpty(bundleName))
            {
                throw new ArgumentException("包名不得为空", nameof(bundleName));
            }

            return GetBaseUrl(attempt) + "/" + bundleName;
        }

        /// <summary>同一包体的全部候选地址（主地址在前），供下载任务在重试时轮转。</summary>
        public string[] GetBundleUrls(string bundleName)
        {
            if (string.IsNullOrEmpty(bundleName))
            {
                throw new ArgumentException("包名不得为空", nameof(bundleName));
            }

            var urls = new string[m_BaseUrls.Length];
            for (int i = 0; i < m_BaseUrls.Length; i++)
            {
                urls[i] = m_BaseUrls[i] + "/" + bundleName;
            }

            return urls;
        }
    }

    /// <summary>
    /// 单次远端请求的公共骨架：发起、查询、传输失败重试、停滞看门狗与完成回调。
    /// 版本号与清单两个原语共用同一生命周期，差异只在地址与完成后的处理。
    /// </summary>
    /// <remarks>
    /// 传输层失败（发起、查询、后端报告失败、停滞超时）与地址相关的内容失败（空响应、哈希不符、
    /// 格式不合法）走同一条重试路径：每次尝试换下一条地址，次数耗尽才判失败。
    /// 单地址时换地址退化成重试同一地址——内容坏则照样坏，只是多花几次退避。
    /// 本地写入失败属于环境问题，换地址无用，直接交给调用方。
    /// </remarks>
    public abstract class RemoteRequestOperation : AsyncOperationBase
    {
        /// <summary>默认重试次数与退避：与包体下载同一口径，避免两套「等多久」的心智模型。</summary>
        public const int DefaultMaxRetries = 3;

        private readonly IDownloadBackend m_Backend;
        private readonly string m_Label;
        private readonly int m_MaxRetries;
        private readonly double[] m_BackoffSeconds;
        private readonly double m_StallTimeoutSeconds;
        private readonly Func<double> m_TimeProvider;
        private string m_RequestId;
        private int m_Attempt;
        private double m_NextAttemptAt;
        private double m_AttemptStartedAt;
        private double m_LastProgressAt;
        private int m_LastObservedBytes;

        protected RemoteRequestOperation(
            IDownloadBackend backend,
            string label,
            int maxRetries = DefaultMaxRetries,
            double[] backoffSeconds = null,
            double stallTimeoutSeconds = 30.0,
            Func<double> timeProvider = null)
        {
            m_Backend = backend ?? throw new ArgumentNullException(nameof(backend));
            m_Label = label ?? string.Empty;
            m_MaxRetries = maxRetries < 0 ? 0 : maxRetries;
            m_BackoffSeconds = backoffSeconds == null || backoffSeconds.Length == 0
                ? new[] { 1.0, 2.0, 4.0 }
                : (double[])backoffSeconds.Clone();
            m_StallTimeoutSeconds = stallTimeoutSeconds;
            m_TimeProvider = timeProvider ?? DefaultTime;
        }

        /// <summary>当前是第几次尝试（0 表示首次）。</summary>
        public int Attempt => m_Attempt;

        /// <summary>开始请求；重复调用无副作用。</summary>
        public void Begin()
        {
            Start();
        }

        /// <summary>请求地址，在发起时求值；实现方按 <see cref="Attempt"/> 选择地址以支持多地址回退。</summary>
        protected abstract string BuildUrl();

        /// <summary>请求成功完成后消费响应体；由子类决定进度与成功或失败。</summary>
        protected abstract void OnCompleted(byte[] data);

        protected override void OnStart()
        {
            StartAttempt();
        }

        private void StartAttempt()
        {
            double now = m_TimeProvider();
            m_AttemptStartedAt = now;
            m_LastProgressAt = now;
            m_LastObservedBytes = 0;

            if (m_Backend.TryStart(BuildUrl(), 0L, out string requestId, out string error))
            {
                m_RequestId = requestId;
                return;
            }

            m_RequestId = null;
            ScheduleRetry("请求发起失败：" + error);
        }

        public void Tick()
        {
            if (IsDone)
            {
                return;
            }

            if (m_RequestId == null)
            {
                // 退避等待中：到点后重新发起。
                if (m_TimeProvider() >= m_NextAttemptAt)
                {
                    StartAttempt();
                }

                return;
            }

            if (!m_Backend.TryQuery(m_RequestId, out DownloadBackendProgress progress, out string queryError))
            {
                CancelRequest();
                ScheduleRetry("请求查询失败：" + queryError);
                return;
            }

            if (progress.Status == EDownloadBackendStatus.Failed)
            {
                CancelRequest();
                ScheduleRetry("请求失败：" + progress.Error);
                return;
            }

            if (progress.Status != EDownloadBackendStatus.Completed)
            {
                ObserveProgress(progress.Data != null ? progress.Data.Length : 0);
                if (IsStalled(out string stallError))
                {
                    CancelRequest();
                    ScheduleRetry(stallError);
                    return;
                }

                SetProgress(0.5f);
                return;
            }

            m_RequestId = null;
            OnCompleted(progress.Data);
        }

        private void ObserveProgress(int bytes)
        {
            if (bytes <= m_LastObservedBytes)
            {
                return;
            }

            m_LastObservedBytes = bytes;
            m_LastProgressAt = m_TimeProvider();
        }

        /// <summary>停滞判定：超过阈值没有任何新字节，说明连接已半开。</summary>
        private bool IsStalled(out string error)
        {
            error = null;
            if (m_StallTimeoutSeconds <= 0)
            {
                return false;
            }

            double idle = m_TimeProvider() - m_LastProgressAt;
            if (idle <= m_StallTimeoutSeconds)
            {
                return false;
            }

            error = "传输停滞：" + idle.ToString("0.0") + " 秒未收到新字节（上限 "
                + m_StallTimeoutSeconds.ToString("0.0") + " 秒）";
            return true;
        }

        private void CancelRequest()
        {
            string requestId = m_RequestId;
            m_RequestId = null;
            if (requestId != null)
            {
                m_Backend.TryCancel(requestId, out _);
            }
        }

        /// <summary>
        /// 本次尝试失败后安排下一次尝试；次数耗尽才把操作判失败。
        /// 传输层失败与内容校验失败都走这里：多地址时下一次尝试会落到备用地址，
        /// 主站返回 200 但内容损坏（旧版本、截断、占位文件）也能靠换地址恢复。
        /// </summary>
        protected void ScheduleRetry(string error)
        {
            if (m_Attempt >= m_MaxRetries)
            {
                SetFailed(m_Label + (m_Attempt == 0 ? "" : "（重试 " + m_Attempt + " 次后仍失败）") + "：" + error);
                return;
            }

            double backoff = m_BackoffSeconds[Math.Min(m_Attempt, m_BackoffSeconds.Length - 1)];
            m_Attempt++;
            m_NextAttemptAt = m_TimeProvider() + backoff;
        }

        protected override void OnUpdate()
        {
            Tick();
        }

        private static double DefaultTime()
        {
            return UnityEngine.Time.realtimeSinceStartupAsDouble;
        }
    }

    /// <summary>请求远端版本号的原语：把响应体解析为版本字符串，失败时给出失败结论。</summary>
    public sealed class RemoteVersionOperation : RemoteRequestOperation
    {
        private readonly RemoteService m_Service;

        public RemoteVersionOperation(
            RemoteService service,
            IDownloadBackend backend,
            int maxRetries = DefaultMaxRetries,
            double[] backoffSeconds = null,
            double stallTimeoutSeconds = 30.0,
            Func<double> timeProvider = null)
            : base(backend, "版本", maxRetries, backoffSeconds, stallTimeoutSeconds, timeProvider)
        {
            m_Service = service ?? throw new ArgumentNullException(nameof(service));
        }

        /// <summary>解析出的版本字符串；未成功时为空。</summary>
        public string Version { get; private set; } = string.Empty;

        protected override string BuildUrl()
        {
            return m_Service.GetVersionUrl(Attempt);
        }

        protected override void OnCompleted(byte[] data)
        {
            string version = Encoding.UTF8.GetString(data).Trim();
            if (version.Length == 0)
            {
                ScheduleRetry("版本响应为空");
                return;
            }

            Version = version;
            SetProgress(1f);
            SetSucceeded();
        }
    }
}
