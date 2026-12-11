using System;
using NextAsset.AsyncOperation;
using NextAsset.Download;
using NextAsset.FileAccess;
using NextAsset.Manifest;
using NextAsset.Platforms;

namespace NextAsset.Loading
{
    /// <summary>
    /// 一站式初始化的可选输入：只放「不同接入方真的会不同」的东西，其余全部走默认值。
    /// <para>
    /// 刻意不做成链式构造器或静态单例：这两个都在把「谁先设值」变成隐式约定，
    /// 而忘设时的错误会推到离原因很远的地方。
    /// </para>
    /// </summary>
    public sealed class BootstrapOptions
    {
        /// <summary>远端基础地址：联机模式必填（或给 <see cref="RemoteBaseUrls"/>），其余模式忽略。</summary>
        public string RemoteBaseUrl { get; set; }

        /// <summary>
        /// 一组有序远端地址（主地址在前）：重试时按尝试次数轮转，主地址不可用时自动换下一个。
        /// 非空时优先于 <see cref="RemoteBaseUrl"/>。
        /// </summary>
        public string[] RemoteBaseUrls { get; set; }

        /// <summary>
        /// 编辑器模拟清单字节：编辑器模拟模式必填。运行期无法自己产出模拟清单
        /// （它由编辑器侧的收集与构建得出），所以这一格必须由调用方给。
        /// </summary>
        public byte[] EditorSimulationManifestBytes { get; set; }

        /// <summary>平台桥接；null 时取 <see cref="PlatformBridgeSelector.Select"/>。</summary>
        public IPlatformBridge PlatformBridge { get; set; }

        /// <summary>清单解密器：只作用于清单字节。</summary>
        public IManifestDecryptor ManifestDecryptor { get; set; }

        /// <summary>包体解密器：构建期挂了加密器就必须在这里配同一套解密。</summary>
        public IBundleDecryptor BundleDecryptor { get; set; }

        /// <summary>下载后端；null 时用标准网络请求实现。</summary>
        public IDownloadBackend DownloadBackend { get; set; }

        /// <summary>加载与调度设置；null 时用 <see cref="LoadingSettings.Default"/>。</summary>
        public LoadingSettings LoadingSettings { get; set; }

        /// <summary>
        /// 联机模式下是否先请求包哈希并校验清单（默认开启）。
        /// 清单尾部的 CRC32 只能发现传输损坏，发现不了整份清单被替换——替换者可以重算 CRC。
        /// </summary>
        public bool VerifyManifestHash { get; set; } = true;

        /// <summary>时间源；退避与停滞判定的用例注入确定性时钟。</summary>
        public Func<double> TimeProvider { get; set; }

        /// <summary>
        /// 指走哪个版本；空 = 跟随远端 `{包名}.version`。
        ///
        /// 存在的理由只有一个：启动失败要能回退到上一版。远端指针指向的版本坏了
        /// （清单缺失、哈希不符、包损坏）时，那一版永远好不了，再重试多少次都是同一个失败；
        /// 而设备上往往还留着上一个能跑的版本 —— 不钉版本就没有办法用它。
        /// 钉住时仍然请求并校验包哈希：回退不等于放行未经校验的清单。
        /// </summary>
        public string PinnedVersion { get; set; }
    }

    /// <summary>
    /// 一站式初始化：把「版本请求 → 包哈希 → 清单下载校验落地 → 建包」四步串成一个操作。
    /// <para>
    /// 为什么需要它：包实例本身只认清单字节（<see cref="PackageInitializeOperation"/>），
    /// 版本链与清单获取在四个原语里，由宿主串联。串这四步与 YooAsset 的初始化是同一件事，
    /// 但由每个接入方各写一遍，就会在「忘了校验哈希」「忘了把清单落到可写来源」这类地方各自
    /// 出一次错。这里只做串联，不新增机制：四个原语与包初始化都照旧可以单独用。
    /// </para>
    /// <para>
    /// 它不下载包体。初始化成功只表示「清单可用、包已建好」；包体由
    /// <see cref="ResourcePackage.CreateDownloaderFromTags"/> 单独下，两步分开才能让
    /// 「进不去游戏」与「下不动补丁」在日志里是两件事。
    /// </para>
    /// </summary>
    public sealed class PackageBootstrapOperation : AsyncOperationBase
    {
        private readonly string m_PackageName;
        private readonly EPackageMode m_Mode;
        private readonly BootstrapOptions m_Options;

        private IPlatformBridge m_Bridge;
        private FileAccessSet m_FileAccess;
        private RemoteService m_Service;
        private IDownloadBackend m_Backend;
        private string m_Version = string.Empty;
        private string m_ExpectedHash = string.Empty;
        private AsyncOperationBase m_Current;

        public PackageBootstrapOperation(string packageName, EPackageMode mode, BootstrapOptions options = null)
        {
            if (string.IsNullOrEmpty(packageName))
            {
                throw new ArgumentException("包名不得为空", nameof(packageName));
            }

            m_PackageName = packageName;
            m_Mode = mode;
            m_Options = options ?? new BootstrapOptions();
            Priority = NextAsset.Utility.NextAssetSettings.CriticalPriority;
        }

        /// <summary>初始化完成后的包实例；失败时为 null。</summary>
        public ResourcePackage Package { get; private set; }

        /// <summary>本次使用的版本号：联机取远端版本，其余取清单里记录的版本；未确定时为空。</summary>
        public string Version { get; private set; } = string.Empty;

        /// <summary>
        /// 本次尝试的版本：版本一确定就有值，失败时也有。
        ///
        /// 与 <see cref="Version"/> 分开是因为它俩答的是不同的问题：Version 是「跑起来的是哪一版」
        /// （失败时为空），这里答「我试的是哪一版」。回退逻辑要拿它判断「回退目标是不是就是刚失败的那一版」——
        /// 只靠 Version 的话，跟随远端指针而失败时永远是空，那个判断就永远不生效。
        /// </summary>
        public string AttemptedVersion => m_Version;

        /// <summary>解析并校验通过的清单；失败时为 null。</summary>
        public PackageManifest Manifest { get; private set; }

        /// <summary>远端服务；联机模式成功创建后非空，其余模式为 null。</summary>
        public RemoteService RemoteService => m_Service;

        protected override void OnStart()
        {
            // 同名包已注册时不继续：CreatePackage 会静默返回既有实例，
            // 于是「这次的清单」被丢掉、运行的是上一次的包，而现象是「改了资源没生效」。
            if (NextAssetSystem.GetPackage(m_PackageName) != null)
            {
                SetFailed(
                    "同名包已注册：" + m_PackageName + "。销毁它（NextAssetSystem.DestroyPackage）后再初始化，"
                    + "否则新清单不会生效。");
                return;
            }

            // 不可用桥接不得进入来源工厂：否则桌面与编辑器会把能力全不可用的平台来源当作可写来源。
            IPlatformBridge selected = m_Options.PlatformBridge ?? PlatformBridgeSelector.Select();
            m_Bridge = selected is UnavailablePlatformBridge ? null : selected;

            switch (m_Mode)
            {
                case EPackageMode.EditorSimulation:
                    StartEditorSimulation();
                    return;

                case EPackageMode.Offline:
                    StartOffline();
                    return;

                case EPackageMode.Online:
                    StartOnline();
                    return;

                default:
                    SetFailed("不支持的包模式：" + m_Mode);
                    return;
            }
        }

        protected override void OnUpdate()
        {
            if (m_Current != null)
            {
                m_Current.Step();
                if (!m_Current.IsDone)
                {
                    return;
                }

                AsyncOperationBase finished = m_Current;
                m_Current = null;
                if (finished.IsFailed)
                {
                    SetFailed(StepName(finished) + "失败：" + finished.Error);
                    return;
                }

                // 成功分支要么接上下一个子操作，要么在这里完成；两者都不需要再进一次推进。
                OnStepSucceeded(finished);
            }
        }

        private void StartEditorSimulation()
        {
            byte[] bytes = m_Options.EditorSimulationManifestBytes;
            if (bytes == null || bytes.Length == 0)
            {
                SetFailed(
                    "编辑器模拟模式必须由调用方提供 BootstrapOptions.EditorSimulationManifestBytes："
                    + "模拟清单由编辑器侧的收集与构建产出，运行期无法自行生成。");
                return;
            }

            StartInitialize(bytes);
        }

        private void StartOffline()
        {
            m_FileAccess = FileAccessFactory.Create(EFileAccessMode.Offline, m_PackageName);
            if (!TryReadOfflineManifest(m_FileAccess.ReadOnly, out byte[] bytes, out string error))
            {
                SetFailed(error);
                return;
            }

            StartInitialize(bytes);
        }

        /// <summary>
        /// 取联机模式要用的有序地址：给了列表就用列表（剔除空项），否则退化为单地址。
        /// 两个都没给时返回 null，由调用方给出可操作的失败原因。
        /// </summary>
        private string[] ResolveRemoteBaseUrls()
        {
            string[] urls = m_Options.RemoteBaseUrls;
            if (urls != null && urls.Length > 0)
            {
                var valid = new System.Collections.Generic.List<string>(urls.Length);
                for (int i = 0; i < urls.Length; i++)
                {
                    if (!string.IsNullOrEmpty(urls[i]))
                    {
                        valid.Add(urls[i]);
                    }
                }

                if (valid.Count > 0)
                {
                    return valid.ToArray();
                }
            }

            return string.IsNullOrEmpty(m_Options.RemoteBaseUrl) ? null : new[] { m_Options.RemoteBaseUrl };
        }

        private void StartOnline()
        {
            string[] remoteBaseUrls = ResolveRemoteBaseUrls();
            if (remoteBaseUrls == null)
            {
                // 缺地址时不能退化成本地加载：那样清单永远停在首包版本，而现象是「热更没生效」。
                SetFailed("联机模式必须提供 BootstrapOptions.RemoteBaseUrl 或 RemoteBaseUrls（远端资源根地址）。");
                return;
            }

            m_Service = new RemoteService(remoteBaseUrls, m_PackageName);
            m_FileAccess = FileAccessFactory.Create(EFileAccessMode.Online, m_PackageName, m_Bridge);

            if (!string.IsNullOrEmpty(m_Options.PinnedVersion))
            {
                // 钉住版本时跳过版本请求：远端指针此刻指向的正是坏的那一版，问了也只能得到它。
                m_Version = m_Options.PinnedVersion;
                SetProgress(0.25f);
                if (m_Options.VerifyManifestHash)
                {
                    Drive(new RemotePackageHashOperation(
                        m_Service, m_Version, Backend(), timeProvider: m_Options.TimeProvider));
                    return;
                }

                StartManifestUpdate(string.Empty);
                return;
            }

            Drive(new RemoteVersionOperation(m_Service, Backend(), timeProvider: m_Options.TimeProvider));
        }

        /// <summary>读内置清单：先读 `{包名}.version` 取版本，再读 `{包名}_{版本}.bytes`。</summary>
        private bool TryReadOfflineManifest(IFileAccess access, out byte[] bytes, out string error)
        {
            bytes = null;
            if (access == null)
            {
                error = "离线模式没有内置来源，无法读取清单。";
                return false;
            }

            string versionFile = PackageFileNaming.GetPackageVersionFileName(m_PackageName);
            FileAccessResult<byte[]> versionRead = access.ReadAllBytes(versionFile);
            if (!versionRead.Success || versionRead.Value == null || versionRead.Value.Length == 0)
            {
                error = "内置版本记录缺失（" + versionFile + "）：构建产物没有随包交付，"
                    + "或采集与打包没有产出内置首包。原因：" + Describe(versionRead.Error);
                return false;
            }

            string version = System.Text.Encoding.UTF8.GetString(versionRead.Value).Trim();
            if (version.Length == 0)
            {
                error = "内置版本记录为空（" + versionFile + "）。";
                return false;
            }

            string manifestFile = PackageFileNaming.GetManifestBinaryFileName(m_PackageName, version);
            FileAccessResult<byte[]> read = access.ReadAllBytes(manifestFile);
            if (!read.Success || read.Value == null || read.Value.Length == 0)
            {
                error = "内置清单缺失（" + manifestFile + "，版本 " + version + "）：原因 "
                    + Describe(read.Error);
                return false;
            }

            m_Version = version;
            bytes = read.Value;
            error = string.Empty;
            return true;
        }

        private void OnStepSucceeded(AsyncOperationBase finished)
        {
            switch (finished)
            {
                case RemoteVersionOperation version:
                    m_Version = version.Version;
                    SetProgress(0.25f);
                    if (m_Options.VerifyManifestHash)
                    {
                        Drive(new RemotePackageHashOperation(
                            m_Service, m_Version, Backend(), timeProvider: m_Options.TimeProvider));
                        return;
                    }

                    StartManifestUpdate(string.Empty);
                    return;

                case RemotePackageHashOperation hash:
                    m_ExpectedHash = hash.Hash;
                    SetProgress(0.5f);
                    StartManifestUpdate(m_ExpectedHash);
                    return;

                case UpdateManifestOperation update:
                    Manifest = update.Manifest;
                    SetProgress(0.75f);
                    if (TryReadPersistedManifest(out byte[] persisted))
                    {
                        StartInitialize(persisted);
                    }

                    return;

                case PackageInitializeOperation initialize:
                    Package = initialize.Package;
                    Version = Package?.Manifest?.PackageVersion ?? m_Version;
                    SetProgress(1f);
                    SetSucceeded();
                    return;

                default:
                    // 新增原语却忘了在这里接下一步时，症状会是「初始化永不完成且没有错误」。
                    // 宁可在这里显式判失败，也不要把卡死留给调用方去找。
                    SetFailed("内部错误：未识别的初始化步骤 " + finished.GetType().Name
                        + " 已完成但没有接手者，流程会永远停在执行中。");
                    return;
            }
        }

        private void StartManifestUpdate(string expectedHash)
        {
            var operation = new UpdateManifestOperation(
                m_Service,
                m_Version,
                Backend(),
                m_FileAccess.Writable,
                m_Options.ManifestDecryptor,
                timeProvider: m_Options.TimeProvider)
            {
                ExpectedHash = expectedHash,
            };
            Drive(operation);
        }

        private void StartInitialize(byte[] manifestBytes)
        {
            if (manifestBytes == null || manifestBytes.Length == 0)
            {
                // 走到这里说明上一步没能给出清单字节，且已写好可操作的原因。
                if (!IsDone)
                {
                    SetFailed("建包失败：清单字节为空。");
                }

                return;
            }

            Drive(new PackageInitializeOperation(
                m_PackageName,
                m_Mode,
                manifestBytes,
                m_Bridge,
                m_Options.ManifestDecryptor,
                m_Options.LoadingSettings,
                m_Options.BundleDecryptor,
                payloadProvider: null,
                remoteBaseUrl: m_Mode == EPackageMode.Online ? m_Options.RemoteBaseUrl : null,
                remoteBaseUrls: m_Mode == EPackageMode.Online ? ResolveRemoteBaseUrls() : null));
        }

        /// <summary>
        /// 联机模式的清单字节取自可写来源：<see cref="UpdateManifestOperation"/> 已校验并落盘，
        /// 这里读回落地文件而不是复用内存对象——建包必须经过「与下次启动完全相同的读回路径」。
        /// </summary>
        private bool TryReadPersistedManifest(out byte[] bytes)
        {
            bytes = null;
            string fileName = PackageFileNaming.GetManifestBinaryFileName(m_PackageName, m_Version);
            FileAccessResult<byte[]> read = m_FileAccess.Writable.ReadAllBytes(fileName);
            if (!read.Success || read.Value == null || read.Value.Length == 0)
            {
                SetFailed("已校验的清单读回失败（" + fileName + "）：原因 " + Describe(read.Error));
                return false;
            }

            bytes = read.Value;
            return true;
        }

        private void Drive(AsyncOperationBase operation)
        {
            if (operation == null)
            {
                SetFailed("内部错误：子操作为空。");
                return;
            }

            m_Current = operation;
            operation.Start();
        }

        /// <summary>下载后端只建一次：每次重试都新建一个后端会让连接与请求表都重新开始。</summary>
        private IDownloadBackend Backend()
        {
            return m_Backend ?? (m_Backend = m_Options.DownloadBackend ?? new UnityWebDownloadBackend());
        }

        private string StepName(AsyncOperationBase operation)
        {
            if (operation is RemoteVersionOperation) return "请求远端版本";
            if (operation is RemotePackageHashOperation) return "请求包哈希";
            if (operation is UpdateManifestOperation) return "更新清单";
            if (operation is PackageInitializeOperation) return "创建资源包";
            return "初始化";
        }

        private static string Describe(string error)
        {
            return string.IsNullOrEmpty(error) ? "来源未返回字节" : error;
        }
    }
}
