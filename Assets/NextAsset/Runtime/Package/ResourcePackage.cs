using System;
using System.Collections.Generic;
using NextAsset.AsyncOperation;
using NextAsset.Download;
using NextAsset.FileAccess;
using NextAsset.Manifest;
using UnityEngine.SceneManagement;

namespace NextAsset.Loading
{
    /// <summary>
    /// 包实例：持有自己的清单、来源组合、包缓存与调度视图，互不共享静态状态。
    /// 全部加载入口接受寻址键、目标类型与优先级，返回句柄。
    /// </summary>
    public sealed class ResourcePackage
    {
        private readonly Dictionary<string, ProviderBase> m_ProvidersByKey = new Dictionary<string, ProviderBase>(StringComparer.Ordinal);

        /// <summary>ResolvePending 与 Destroy 的复用缓冲区：后者每帧都可能遍历全部提供者。</summary>
        private readonly List<ProviderBase> m_ProviderBuffer = new List<ProviderBase>();

        /// <summary>还没解析的提供者：每帧只推进这一集，已解析的不再参与遍历。</summary>
        private readonly List<ProviderBase> m_ActiveProviders = new List<ProviderBase>();
        private readonly IAssetEngine m_Engine;
        private readonly LoadingSettings m_Settings;
        private bool m_Destroyed;
        private readonly List<LoadBundleOperation> m_Loads = new List<LoadBundleOperation>();

        public ResourcePackage(
            string packageName,
            EPackageMode mode,
            PackageManifest manifest,
            IFileAccess readOnly,
            IFileAccess writable,
            IAssetEngine engine,
            LoadingSettings settings,
            Func<double> timeProvider = null,
            IBundleDecryptor bundleDecryptor = null,
            IBundlePayloadProvider payloadProvider = null,
            string remoteBaseUrl = null,
            string[] remoteBaseUrls = null)
        {
            PackageName = packageName ?? string.Empty;
            Mode = mode;
            // 远端地址在初始化那一刻固定下来：包不解析版本链，但下载与清单请求都要从它派生地址，
            // 而调用方不该被要求把它再存一份——那是使用方最容易漏、且漏了要到第一次下载才暴露的东西。
            // 给出一组有序地址时按顺序回退，单个地址与一组单元素地址行为一致。
            RemoteService = remoteBaseUrls != null && remoteBaseUrls.Length > 0
                ? new RemoteService(remoteBaseUrls, PackageName)
                : string.IsNullOrEmpty(remoteBaseUrl) ? null : new RemoteService(remoteBaseUrl, PackageName);
            Manifest = manifest;
            m_Settings = settings ?? LoadingSettings.Default;
            m_Engine = engine ?? CreateDefaultEngine(mode);
            Cache = new BundleCache(m_Engine, readOnly, writable, m_Settings, timeProvider,
                mode == EPackageMode.EditorSimulation, bundleDecryptor);
            if (payloadProvider != null)
            {
                Cache.PayloadProvider = payloadProvider;
            }
            Scheduler = new PriorityScheduler(m_Settings.RuntimeSettings, timeProvider)
            {
                Registry = new SharedWorkRegistry(),
            };
            Cache.Registry = Scheduler.Registry;
        }

        public string PackageName { get; }

        public EPackageMode Mode { get; }

        public PackageManifest Manifest { get; }

        /// <summary>远端服务；只有初始化时给出远端地址的包上非空，其余（离线、编辑器模拟）为 null。</summary>
        public RemoteService RemoteService { get; }

        /// <summary>远端基础地址（首个地址）；未提供时为空字符串。下载器由它派生包体地址。</summary>
        public string RemoteBaseUrl => RemoteService == null ? string.Empty : RemoteService.BaseUrl;

        /// <summary>全部有序远端地址；未提供时为空数组。重试按顺序回退到下一个地址。</summary>
        public IReadOnlyList<string> RemoteBaseUrls => RemoteService == null ? Array.Empty<string>() : RemoteService.BaseUrls;

        public BundleCache Cache { get; }

        /// <summary>本包独占的加载调度视图。</summary>
        public PriorityScheduler Scheduler { get; }

        public int ProviderCount => m_ProvidersByKey.Count;

        /// <summary>仍在推进（未解析）的提供者数量；空闲时应为 0，而不是留着每帧扫。</summary>
        public int ActiveProviderCount => m_ActiveProviders.Count;

        internal IAssetEngine Engine => m_Engine;

        /// <summary>寻址键是否可解析；包销毁后恒为 false。</summary>
        public bool IsLocationValid(string address)
        {
            return !m_Destroyed && TryResolveEntry(address, out _, out _, out _);
        }

        /// <summary>查询寻址键对应的资源与所属包体；失败返回 <see cref="AssetInfo.IsValid"/> 为 false 的实例。</summary>
        public AssetInfo GetAssetInfo(string address)
        {
            if (!IsLocationValid(address)
                || !TryResolveEntry(address, out AssetEntry entry, out BundleEntry bundle, out _))
            {
                return default;
            }

            return new AssetInfo(address, entry.AssetPath, entry.AssetName, bundle.BundleName, entry.BundleIndex);
        }

        /// <summary>包级详情；清单未就绪时规模为 0。</summary>
        public PackageDetails GetPackageDetails()
        {
            return new PackageDetails(
                PackageName,
                Manifest == null ? string.Empty : Manifest.PackageVersion,
                Manifest == null ? 0 : Manifest.Assets.Count,
                Manifest == null ? 0 : Manifest.Bundles.Count);
        }

        /// <summary>把寻址键解析为资源条目与所属包条目。</summary>
        internal bool TryResolveEntry(string address, out AssetEntry entry, out BundleEntry bundle, out string error)
        {
            entry = null;
            bundle = null;
            error = string.Empty;

            if (Manifest == null)
            {
                error = "清单未就绪";
                return false;
            }

            if (!Manifest.TryGetAsset(address, out entry) || entry == null)
            {
                entry = null;
                error = "寻址键不存在: " + address;
                return false;
            }

            if (entry.BundleIndex < 0 || entry.BundleIndex >= Manifest.Bundles.Count)
            {
                error = "包下标越界: " + entry.BundleIndex;
                entry = null;
                return false;
            }

            bundle = Manifest.Bundles[entry.BundleIndex];
            return true;
        }

        /// <summary>
        /// 先加载全部依赖包，再加载目标包：依赖包未就绪时目标包内的资源无法解析。
        /// 同时登记依赖关系，使依赖方继承本加载器的有效优先级。
        /// </summary>
        internal void RequestLoadWithDependencies(
            BundleLoader loader, AssetEntry entry, int priority, Action<BundleLoader, string> onLoaded)
        {
            if (loader == null)
            {
                onLoaded?.Invoke(null, "包加载器为空");
                return;
            }

            var dependencies = new List<BundleLoader>();
            if (entry != null && entry.DependencyBundleIndices != null && Manifest != null)
            {
                for (int i = 0; i < entry.DependencyBundleIndices.Count; i++)
                {
                    int index = entry.DependencyBundleIndices[i];
                    if (index < 0 || index >= Manifest.Bundles.Count)
                    {
                        continue;
                    }

                    BundleEntry dependencyEntry = Manifest.Bundles[index];
                    BundleLoader dependency = Cache.GetOrCreate(
                        dependencyEntry.BundleName, dependencyEntry.GetFileName(Manifest.OutputNameStyle));
                    dependency.AddDependent(loader);
                    dependencies.Add(dependency);
                }
            }

            if (dependencies.Count == 0)
            {
                RequestLoad(loader, priority, (loaded, error) => onLoaded?.Invoke(loaded, error));
                return;
            }

            int remaining = dependencies.Count;
            string dependencyError = null;
            for (int i = 0; i < dependencies.Count; i++)
            {
                RequestLoad(dependencies[i], priority, (dependency, error) =>
                {
                    if (dependencyError == null)
                    {
                        if (!string.IsNullOrEmpty(error))
                        {
                            dependencyError = "依赖包加载失败: " + error;
                        }
                        else if (dependency == null || dependency.IsFailed)
                        {
                            dependencyError = "依赖包加载失败";
                        }
                    }

                    remaining--;
                    if (remaining > 0)
                    {
                        return;
                    }

                    if (dependencyError != null)
                    {
                        // 只把失败交给本次请求：把 IsFailed 钉在共享加载器上会让同包其它资源一起变砖，
                        // 而依赖缺失是可恢复的（补下载后再加载就应当成功）。
                        onLoaded?.Invoke(loader, dependencyError);
                        return;
                    }

                    RequestLoad(loader, priority, (loaded, error2) => onLoaded?.Invoke(loaded, error2));
                });
            }
        }

        /// <summary>
        /// 请求加载某个包：已加载则同步回调，在途则合并等待者，否则提交一个占用准入槽位的加载操作。
        /// </summary>
        internal void RequestLoad(BundleLoader loader, int priority, Action<BundleLoader, string> onLoaded)
        {
            if (m_Destroyed)
            {
                onLoaded?.Invoke(loader, "资源包已销毁");
                return;
            }
            if (loader == null)
            {
                onLoaded?.Invoke(null, "包加载器为空");
                return;
            }

            if (loader.IsLoaded && !loader.IsUnloaded)
            {
                onLoaded?.Invoke(loader, null);
                return;
            }

            if (loader.Waiting != null)
            {
                loader.Waiting.Add(onLoaded);
                return;
            }

            loader.Waiting = new List<Action<BundleLoader, string>> { onLoaded };
            var operation = new LoadBundleOperation(Cache, loader, priority);
            m_Loads.Add(operation);
            operation.AddCompletionCallback(_ =>
            {
                m_Loads.Remove(operation);
                List<Action<BundleLoader, string>> waiting = loader.Waiting;
                loader.Waiting = null;
                if (waiting == null)
                {
                    return;
                }

                string error = loader.IsFailed ? loader.Error : null;
                for (int i = 0; i < waiting.Count; i++)
                {
                    waiting[i]?.Invoke(loader, error);
                }
            });
            Scheduler.Submit(operation, loader.BundleName);
        }

        public AssetHandle LoadAssetAsync(string address, Type assetType, int priority)
        {
            return Load(new AssetHandle(address, priority), address, ELoadKind.Asset, assetType, priority);
        }

        public SubAssetsHandle LoadSubAssetsAsync(string address, Type assetType, int priority)
        {
            return Load(new SubAssetsHandle(address, priority), address, ELoadKind.SubAssets, assetType, priority);
        }

        public AllAssetsHandle LoadAllAssetsAsync(string address, int priority)
        {
            return Load(new AllAssetsHandle(address, priority), address, ELoadKind.All, null, priority);
        }

        /// <summary>
        /// 同步加载单个资源：包体与资源都在当前调用栈里创建完成，返回时句柄已处于完成态。
        /// 只支持本地来源；URL 来源或引擎不支持同步接口时，句柄以明确错误结束，不会抛异常。
        /// </summary>
        public AssetHandle LoadAssetSync(string address, Type assetType, int priority = 0)
        {
            return LoadSync(new AssetHandle(address, priority), address, ELoadKind.Asset, assetType, priority);
        }

        public SubAssetsHandle LoadSubAssetsSync(string address, Type assetType, int priority = 0)
        {
            return LoadSync(new SubAssetsHandle(address, priority), address, ELoadKind.SubAssets, assetType, priority);
        }

        public AllAssetsHandle LoadAllAssetsSync(string address, int priority = 0)
        {
            return LoadSync(new AllAssetsHandle(address, priority), address, ELoadKind.All, null, priority);
        }

        private THandle LoadSync<THandle>(THandle handle, string address, ELoadKind kind, Type assetType, int priority)
            where THandle : HandleBase
        {
            if (m_Destroyed)
            {
                handle.Invalidate("资源包已销毁");
                return handle;
            }

            Attach(ShareKeyOf(address, kind, assetType) + "|sync",
                () => new SyncAssetProvider(this, address, kind, assetType, priority), handle);
            return handle;
        }

        /// <summary>
        /// 同步把目标包与它的依赖包装进缓存：与 <see cref="RequestLoadWithDependencies"/> 同一套依赖边，
        /// 但每一步都在当前栈里完成。依赖包失败时目标包不再尝试创建。
        /// </summary>
        internal bool TryEnsureBundleImmediately(
            AssetEntry entry, BundleEntry bundle, BundleLoader loader, out string error)
        {
            error = string.Empty;
            if (PayloadProviders.RequiresUrlFetch)
            {
                error = "当前平台的内置目录只能通过 URL 读取，不支持同步加载，请改用异步加载";
                return false;
            }

            if (!(m_Engine is ISyncAssetEngine engine))
            {
                error = "当前引擎不支持同步加载";
                return false;
            }

            if (entry != null && entry.DependencyBundleIndices != null && Manifest != null)
            {
                for (int i = 0; i < entry.DependencyBundleIndices.Count; i++)
                {
                    int index = entry.DependencyBundleIndices[i];
                    if (index < 0 || index >= Manifest.Bundles.Count)
                    {
                        continue;
                    }

                    BundleEntry dependencyEntry = Manifest.Bundles[index];
                    BundleLoader dependency = Cache.GetOrCreate(
                        dependencyEntry.BundleName, dependencyEntry.GetFileName(Manifest.OutputNameStyle));
                    dependency.AddDependent(loader);
                    if (!TryLoadBundleImmediately(engine, dependency, out error))
                    {
                        return false;
                    }
                }
            }

            return TryLoadBundleImmediately(engine, loader, out error);
        }

        /// <summary>同步取包体并创建本机包。与 LoadBundleOperation 的成功收尾保持同一组状态字段。</summary>
        private bool TryLoadBundleImmediately(ISyncAssetEngine engine, BundleLoader loader, out string error)
        {
            error = string.Empty;
            if (loader.IsLoaded)
            {
                return true;
            }

            if (loader.IsFailed)
            {
                error = string.IsNullOrEmpty(loader.Error) ? "包加载失败: " + loader.BundleName : loader.Error;
                return false;
            }

            if (loader.InFlightLoads > 0)
            {
                error = "包正在异步加载，不能同步完成: " + loader.BundleName;
                return false;
            }

            IEngineRequest request;
            if (Cache.CanReadPayloadDirectly
                && Cache.PayloadProvider is IDirectPathPayloadProvider direct
                && direct.TryGetPhysicalPath(loader.FileName, out string physicalPath))
            {
                Cache.MarkDiskRead();
                request = engine.CreateBundleFromPathImmediate(
                    loader.BundleName, physicalPath, loader.RefreshPriority());
            }
            else
            {
                object fetch = Cache.PayloadProvider.BeginFetch(loader.FileName);
                EPayloadFetchStatus status = Cache.PayloadProvider.TryTake(fetch, out byte[] raw, out string fetchError);
                if (status != EPayloadFetchStatus.Succeeded)
                {
                    Cache.PayloadProvider.Abandon(fetch);
                    error = status == EPayloadFetchStatus.Pending
                        ? "包体来源不支持同步读取，请改用异步加载: " + loader.BundleName
                        : fetchError;
                    return false;
                }

                if (!Cache.TryDecryptPayload(loader.FileName, raw, out byte[] payload, out string decryptError))
                {
                    error = decryptError;
                    return false;
                }

                Cache.MarkDiskRead();
                request = engine.CreateBundleImmediate(
                    loader.BundleName, payload, loader.RefreshPriority());
            }

            if (request == null || !request.IsDone)
            {
                error = "同步包创建没有立即完成: " + loader.BundleName;
                return false;
            }

            if (!request.IsSucceeded)
            {
                error = string.IsNullOrEmpty(request.Error) ? "包创建失败: " + loader.BundleName : request.Error;
                loader.IsFailed = true;
                loader.Error = error;
                return false;
            }

            loader.ParseCount++;
            loader.BundleRequest = request;
            loader.IsLoaded = true;
            loader.IsFailed = false;
            loader.IsUnloaded = false;
            loader.Error = string.Empty;
            loader.UnloadAt = double.PositiveInfinity;
            return true;
        }

        /// <summary>
        /// 三种加载唯一的差别是句柄类型、加载种类与资源类型；共享键与提供者的构造只在这里写一次，
        /// 免得某一支被改动后与另外两支语义分叉。
        /// </summary>
        private THandle Load<THandle>(THandle handle, string address, ELoadKind kind, Type assetType, int priority)
            where THandle : HandleBase
        {
            Attach(ShareKeyOf(address, kind, assetType),
                () => new AssetProvider(this, address, kind, assetType, priority), handle);
            return handle;
        }

        /// <summary>
        /// 场景也按清单条目解析：先加载场景所属的包，再按包内加载键加载场景。
        /// 寻址键不是路径，包内加载键才是引擎认识的那个键。
        /// </summary>
        public SceneHandle LoadSceneAsync(string address, LoadSceneMode mode, bool allowActivation, int priority)
        {
            var handle = new SceneHandle(address, priority);
            if (!TryResolveEntry(address, out AssetEntry entry, out _, out string error))
            {
                handle.Invalidate(error);
                return handle;
            }

            Attach(ShareKeyOf(address, ELoadKind.Scene, typeof(Scene)) + "|" + (int)mode,
                () => new SceneProvider(this, address, entry, mode, allowActivation, priority), handle);
            return handle;
        }

        private static string ShareKeyOf(string address, ELoadKind kind, Type assetType)
        {
            return (address ?? string.Empty) + "|" + (int)kind + "|" + (assetType?.FullName ?? string.Empty);
        }

        /// <summary>
        /// 预热某地址所属的包与它的依赖包；完成后正式加载应当直接命中缓存。
        /// 返回的操作由调度器驱动（与加载同一准入通道），不需要调用方额外推进。
        /// </summary>
        public EnsureBundleOperation EnsureBundleAsync(string address, int priority)
        {
            var operation = new EnsureBundleOperation(this, address, priority);
            NextAsset.AsyncOperation.AsyncOperationSystem.Submit(operation, "ensure:" + PackageName + ":" + address);
            return operation;
        }

        /// <summary>
        /// 按标签创建下载器：把「远端地址、可写来源、下载后端、并发与重试」四类参数收敛成两个数字。
        /// <para>
        /// 只有联机模式的包能建下载器：离线与编辑器模拟没有可写沙箱也没有远端地址，
        /// 在它们身上返回一个空下载器只会把「本模式不下包」变成调用方的隐式知识。
        /// </para>
        /// </summary>
        /// <param name="tags">标签筛选；null 或空数组表示全部包体，与 <see cref="DownloaderOperation.FromTags"/> 一致。</param>
        /// <param name="totalConcurrency">总并发；需 ≥1。大于等于 3 时留 2 个 VIP 槽位，否则不留。</param>
        /// <param name="maxRetries">单个包体的最大重试次数。</param>
        /// <param name="backend">下载后端；null 时用标准网络请求实现。</param>
        /// <param name="skipUpToDate">
        /// 为真时跳过本地已存在且大小一致的包体（首包已内置的条目不会被重下）。默认**开**，与
        /// <see cref="DownloaderOperation.FromTags"/> 的默认（关）不同：那个底层原语保持「全量下载」的旧语义，
        /// 而这个入口面向业务，热更场景下重下全部包体是纯浪费。
        /// <para>
        /// 判据是「文件存在且大小一致」，不看内容也在计划阶段不读全文件——所以同尺寸的内容变更检不出来，
        /// 它只在「版本号变了、包体大小也变了」时保证正确；可疑时传 false 强制全量。
        /// </para>
        /// </param>
        /// <param name="timeProvider">时间源；测龄/退避用例注入确定性时钟。</param>
        public DownloaderOperation CreateDownloaderFromTags(
            string[] tags = null,
            int totalConcurrency = 8,
            int maxRetries = 3,
            IDownloadBackend backend = null,
            bool skipUpToDate = true,
            Func<double> timeProvider = null)
        {
            if (Mode != EPackageMode.Online)
            {
                throw new InvalidOperationException(
                    "只有联机（Online）模式的包能创建下载器，当前模式是 " + Mode
                    + "。离线与编辑器模拟的包没有远端地址与可写沙箱。");
            }

            if (RemoteService == null)
            {
                throw new InvalidOperationException(
                    "包 '" + PackageName + "' 没有远端地址，无法创建下载器。"
                    + "初始化时把远端地址交给 PackageBootstrapOperation.RemoteBaseUrl 或 CreatePackage 的 remoteBaseUrl 参数。");
            }

            if (totalConcurrency < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(totalConcurrency), totalConcurrency, "总并发必须为正数。");
            }

            IFileAccess writable = Cache.Writable;
            if (writable == null)
            {
                throw new InvalidOperationException("包 '" + PackageName + "' 没有可写来源，无法下载包体。");
            }

            // VIP 预留不得吃掉全部槽位：1 到 2 个并发时不留预留，否则 DownloadSettings 会拒绝构造。
            int vipReservedSlots = totalConcurrency >= 3 ? 2 : 0;
            var settings = new DownloadSettings(
                totalConcurrency: totalConcurrency,
                vipReservedSlots: vipReservedSlots,
                maxRetries: maxRetries);

            // 只构造任务集合，不开始传输：由调用方 Begin/Submit 决定节拍，与 YooAsset 的下载器同形状。
            return DownloaderOperation.FromTags(
                Manifest,
                tags ?? Array.Empty<string>(),
                RemoteService,
                settings,
                backend ?? new UnityWebDownloadBackend(),
                writable,
                timeProvider,
                skipUpToDate);
        }

        /// <summary>
        /// 该地址需要从远端补下多少字节：按清单记录的大小减去本地已有文件大小，本地缺失即整包大小。
        /// 依赖包一并计入。本地没有大小记录（旧产物）时按整包大小处理，宁可高估。
        /// </summary>
        public long GetDownloadSize(string address)
        {
            if (!TryResolveEntry(address, out AssetEntry entry, out BundleEntry bundle, out _))
            {
                return 0L;
            }

            // 一次调用共用一个已访问集合：每个包体只应计一次，逐包新建集合等于没去重。
            var visited = new HashSet<string>(StringComparer.Ordinal);
            long total = RemainingBytesOf(bundle, visited);
            if (entry.DependencyBundleIndices != null)
            {
                for (int i = 0; i < entry.DependencyBundleIndices.Count; i++)
                {
                    int index = entry.DependencyBundleIndices[i];
                    if (index < 0 || index >= Manifest.Bundles.Count)
                    {
                        continue;
                    }

                    total += RemainingBytesOf(Manifest.Bundles[index], visited);
                }
            }

            return total;
        }

        private long RemainingBytesOf(BundleEntry bundle, HashSet<string> visited)
        {
            if (bundle == null || !visited.Add(bundle.BundleName) || bundle.FileSize <= 0)
            {
                return 0L;
            }

            string fileName = bundle.GetFileName(Manifest.OutputNameStyle);
            if (!Cache.WritableExistsOrReadable(fileName, out long localSize))
            {
                return bundle.FileSize;
            }

            long remaining = bundle.FileSize - localSize;
            return remaining > 0 ? remaining : 0L;
        }

        /// <summary>
        /// 清理缓存：按范围释放内存中的包体与资源、按需删除磁盘上不再被清单引用的包体文件。
        /// </summary>
        /// <param name="filter">清理筛选（标签/地址）；null 或空筛选表示清理全部，与旧行为一致。</param>
        public ClearCacheOperation ClearCacheAsync(ECacheClearScope scope = ECacheClearScope.MemoryAndDisk, CacheClearFilter filter = null)
        {
            var operation = new ClearCacheOperation(this, scope, filter);
            NextAsset.AsyncOperation.AsyncOperationSystem.Submit(operation, "clear:" + PackageName);
            return operation;
        }

        /// <summary>回收未使用资源：释放引用归零的包体并让引擎回收不可达的资源对象。</summary>
        public UnloadUnusedAssetsOperation UnloadUnusedAssetsAsync(int maxLoopCount = UnloadUnusedAssetsOperation.DefaultMaxLoopCount)
        {
            var operation = new UnloadUnusedAssetsOperation(this, maxLoopCount);
            NextAsset.AsyncOperation.AsyncOperationSystem.Submit(operation, "unload-unused:" + PackageName);
            return operation;
        }

        /// <summary>释放全部包体（含仍被引用的）；销毁包与清理缓存共用。</summary>
        internal int ReleaseAllBundles()
        {
            return Cache.ReleaseAll();
        }

        /// <summary>按逻辑包名释放包体（跳过仍在用的）；清理筛选走这条路径。</summary>
        internal int ReleaseBundles(HashSet<string> bundleNames)
        {
            return Cache.ReleaseMatching(bundleNames);
        }

        /// <summary>
        /// 当前清单引用的全部包体文件名：磁盘清理要对每个文件判一次是否在用，
        /// 逐个文件扫清单是 O(文件数 × 包体数)，一次建集后是 O(文件数 + 包体数)。
        /// </summary>
        /// <summary>当前已加载进内存的包体文件名；磁盘清理用它避免抽走正在使用的文件。</summary>
        internal HashSet<string> LoadedBundleFileNames()
        {
            return Cache.LoadedFileNames();
        }

        internal HashSet<string> InUseFileNames()
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            if (Manifest == null)
            {
                return names;
            }

            var bundles = Manifest.Bundles;
            for (int i = 0; i < bundles.Count; i++)
            {
                BundleEntry bundle = bundles[i];
                if (bundle != null)
                {
                    names.Add(bundle.GetFileName(Manifest.OutputNameStyle));
                }
            }

            return names;
        }

        /// <summary>当前状态转储：供工单与日志使用；不含本地绝对路径。</summary>
        public string DumpState(bool failuresOnly = false)
        {
            return PackageDiagnostics.Dump(this, failuresOnly);
        }

        public int ForceUnloadUnused()
        {
            return Cache.ForceUnloadUnused();
        }

        /// <summary>收到切场景通知：时间窗收紧为零并立即回收已归零的包。</summary>
        public void NotifySceneUnloaded()
        {
            Cache.OnSceneUnloaded();
        }

        /// <summary>推进一帧：先做加载准入与推进，再消费完成请求，最后推进延迟卸载。</summary>
        public void Tick()
        {
            Scheduler.Tick();
            ResolvePending();
            Cache.Tick();
        }

        /// <summary>销毁包：释放该包全部提供者与包加载器，不影响其他包。</summary>
        public void Destroy()
        {
            if (m_Destroyed) return;
            m_Destroyed = true;
            Cache.MarkDestroyed();
            // 独立快照不能复用 Tick 的缓冲区：完成回调可以销毁本包。
            var providers = new List<ProviderBase>(m_ProvidersByKey.Values);
            m_ProvidersByKey.Clear();
            for (int i = 0; i < providers.Count; i++)
            {
                var handles = new List<HandleBase>(providers[i].Handles);
                for (int h = 0; h < handles.Count; h++)
                {
                    handles[h].Invalidate("资源包已销毁");
                    providers[i].ReleaseHandle(handles[h]);
                }
            }

            foreach (var operation in m_Loads.ToArray()) operation.Cancel();
            Scheduler.RemoveCompleted();

            // 兜底：释放路径会经 Retire 清空活跃集，这里保证即使某个提供者没走释放也不留悬挂引用。
            for (int i = 0; i < m_ActiveProviders.Count; i++)
            {
                m_ActiveProviders[i].ActiveIndex = -1;
            }

            m_ActiveProviders.Clear();

            // 全部句柄已失效：这里必须无条件释放本机包体。依赖边会让「引用计数归零」看起来不成立，
            // 依赖方已随包一起销毁，靠 ForceUnloadUnused 会把依赖包永久留在内存里。
            Cache.ReleaseAll();
        }

        /// <summary>
        /// 同一复用键只创建一个提供者：第二个句柄共享它，不重复调用引擎加载接口。
        /// 复用判据是「未销毁且未失败」：失败是提供者的终态，但引擎侧失败往往是可恢复的，
        /// 重试同一复用键必须重新发起加载，不能把旧失败结论回填给新句柄。
        /// 不用「IsFailed && Handles.Count == 0」：ReleaseHandle 在最后一个句柄释放时已把提供者置为已销毁，
        /// 那种情况本来就命中未销毁判据重建成新提供者，写成那样等于死代码。
        /// </summary>
        private void Attach(string shareKey, Func<ProviderBase> factory, HandleBase handle)
        {
            if (m_Destroyed)
            {
                handle.Invalidate("资源包已销毁");
                return;
            }
            if (m_ProvidersByKey.TryGetValue(shareKey, out ProviderBase existing)
                && !existing.IsDestroyed
                && !existing.IsFailed)
            {
                existing.AttachHandle(handle);
                return;
            }

            ProviderBase provider = factory();
            provider.ShareKey = shareKey;
            provider.Retired = Retire;
            m_ProvidersByKey[shareKey] = provider;
            provider.AttachHandle(handle);
            provider.Provide();
            if (!provider.IsResolved)
            {
                Activate(provider);
            }
        }

        /// <summary>把提供者放进活跃集：已解析的放进来就是每帧空转，所以只在未解析时调用。</summary>
        private void Activate(ProviderBase provider)
        {
            if (provider.ActiveIndex >= 0)
            {
                return;
            }

            provider.ActiveIndex = m_ActiveProviders.Count;
            m_ActiveProviders.Add(provider);
        }

        /// <summary>把提供者移出活跃集：靠位置换除法做到 O(1)，释放大批句柄时不会退化成平方级。</summary>
        private void Deactivate(ProviderBase provider)
        {
            int index = provider.ActiveIndex;
            if (index < 0)
            {
                return;
            }

            int last = m_ActiveProviders.Count - 1;
            if (index != last)
            {
                ProviderBase moved = m_ActiveProviders[last];
                m_ActiveProviders[index] = moved;
                moved.ActiveIndex = index;
            }

            m_ActiveProviders.RemoveAt(last);
            provider.ActiveIndex = -1;
        }

        /// <summary>
        /// 提供者被销毁（最后一个句柄释放）时立刻摘除：共享表与活跃集都不能等下一帧才干净，
        /// 否则已释放的包体会挂到下一个 Tick 才从内存里消失。
        /// </summary>
        private void Retire(ProviderBase provider)
        {
            if (provider.ShareKey != null
                && m_ProvidersByKey.TryGetValue(provider.ShareKey, out ProviderBase current)
                && ReferenceEquals(current, provider))
            {
                m_ProvidersByKey.Remove(provider.ShareKey);
            }

            Deactivate(provider);
        }

        private void ResolvePending()
        {
            // 复用缓冲区：宿主每帧调用，不能每帧 new 一个列表。
            m_ProviderBuffer.Clear();
            m_ProviderBuffer.AddRange(m_ActiveProviders);

            // 只推进未解析的提供者：已解析的由 Attach 直接复用结果，不需要每帧再问一遍。
            for (int i = 0; i < m_ProviderBuffer.Count; i++)
            {
                ProviderBase provider = m_ProviderBuffer[i];
                if (provider.IsDestroyed)
                {
                    // 销毁路径本应已摘除，这里只兜底，不参与常规推进。
                    Deactivate(provider);
                    continue;
                }

                provider.RefreshProgress();
                if (provider.TryResolveRequest())
                {
                    Deactivate(provider);
                }
            }

            m_ProviderBuffer.Clear();
        }

        private static IAssetEngine CreateDefaultEngine(EPackageMode mode)
        {
#if UNITY_EDITOR
            if (mode == EPackageMode.EditorSimulation)
            {
                return new EditorAssetEngine();
            }
#endif
            return new UnityAssetEngine();
        }
    }
}
