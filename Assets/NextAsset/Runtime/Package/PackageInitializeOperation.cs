using NextAsset.AsyncOperation;
using NextAsset.FileAccess;
using NextAsset.Manifest;

namespace NextAsset.Loading
{
    /// <summary>
    /// 包初始化：按显式模式装配来源组合、解析清单并注册包实例。
    /// 联机模式下把平台桥接交给来源工厂；桥接为不可用桥接时改传空，保证非平台运行时走沙盒来源。
    /// </summary>
    public sealed class PackageInitializeOperation : AsyncOperationBase
    {
        private readonly string m_PackageName;
        private readonly EPackageMode m_Mode;
        private readonly byte[] m_ManifestBytes;
        private readonly IPlatformBridge m_PlatformBridge;
        private readonly IManifestDecryptor m_Decryptor;
        private readonly IBundleDecryptor m_BundleDecryptor;
        private readonly IBundlePayloadProvider m_PayloadProvider;
        private readonly LoadingSettings m_Settings;
        private readonly string m_RemoteBaseUrl;
        private readonly string[] m_RemoteBaseUrls;

        /// <param name="decryptor">清单解密器：只作用于清单字节。</param>
        /// <param name="bundleDecryptor">
        /// 包体解密器：作用于每一个包体。构建期挂了加密器就必须在这里配同一套解密，
        /// 否则包体无法被引擎识别，表现为「包创建失败」。
        /// </param>
        /// <param name="remoteBaseUrl">
        /// 远端基础地址：仅联机模式有意义，落地到包实例上，供 <code>CreateDownloaderFromTags</code> 派生包体地址。
        /// 不给时包仍能加载已在本地的包体，但建不出下载器。
        /// </param>
        public PackageInitializeOperation(
            string packageName,
            EPackageMode mode,
            byte[] manifestBytes,
            IPlatformBridge platformBridge,
            IManifestDecryptor decryptor,
            LoadingSettings settings = null,
            IBundleDecryptor bundleDecryptor = null,
            IBundlePayloadProvider payloadProvider = null,
            string remoteBaseUrl = null,
            string[] remoteBaseUrls = null)
        {
            m_PackageName = packageName ?? string.Empty;
            m_Mode = mode;
            m_ManifestBytes = manifestBytes;
            m_PlatformBridge = platformBridge;
            m_Decryptor = decryptor;
            m_BundleDecryptor = bundleDecryptor;
            m_PayloadProvider = payloadProvider;
            m_Settings = settings ?? LoadingSettings.Default;
            m_RemoteBaseUrl = remoteBaseUrl;
            m_RemoteBaseUrls = remoteBaseUrls;
        }

        public ResourcePackage Package { get; private set; }

        protected override void OnStart()
        {
            if (m_ManifestBytes == null || m_ManifestBytes.Length == 0)
            {
                SetFailed("清单字节为空");
                return;
            }

            // 不可用桥接不得进入来源工厂：否则桌面与编辑器会把能力全不可用的平台来源当作可写来源。
            IPlatformBridge bridge = m_PlatformBridge is UnavailablePlatformBridge ? null : m_PlatformBridge;

            EFileAccessMode accessMode = m_Mode == EPackageMode.EditorSimulation
                ? EFileAccessMode.EditorSimulation
                : m_Mode == EPackageMode.Offline ? EFileAccessMode.Offline : EFileAccessMode.Online;

            // 清单解密器与包体解密器是两个不同的挂载点：清单解密在下方 ManifestReadOptions 里生效，
            // 包体解密随包实例一起注入加载器，对所有来源统一生效，不经过来源工厂。
            FileAccessSet set = FileAccessFactory.Create(accessMode, m_PackageName, bridge);

            var options = new ManifestReadOptions
            {
                VerifyIntegrity = true,
                Decrypt = m_Decryptor != null,
                Decryptor = m_Decryptor,
                PackageName = m_PackageName,
            };

            if (!ManifestDeserializer.TryRead(m_ManifestBytes, options, out PackageManifest manifest, out string error))
            {
                SetFailed(string.IsNullOrEmpty(error) ? "清单解析失败" : error);
                return;
            }

            // WebGL 与小游戏平台的内置包体是 URL，必须换成异步 URL 供给；其余平台沿用本地同步读取。
            IBundlePayloadProvider payloadProvider = m_PayloadProvider
                ?? PayloadProviders.CreateFor(m_Mode, m_PackageName, bridge, set);

            Package = NextAssetSystem.CreatePackage(
                m_PackageName, m_Mode, manifest, set.ReadOnly, set.Writable, null, m_Settings,
                m_BundleDecryptor, payloadProvider, m_RemoteBaseUrl, m_RemoteBaseUrls);
            SetSucceeded();
        }
    }
}
