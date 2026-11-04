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
            string remoteBaseUrl = null)
        {
            PackageName = packageName ?? string.Empty;
            Mode = mode;
            // 远端地址在初始化那一刻固定下来：包不解析版本链，但下载与清单请求都要从它派生地址，
            // 而调用方不该被要求把它再存一份——那是使用方最容易漏、且漏了要到第一次下载才暴露的东西。
            RemoteService = string.IsNullOrEmpty(remoteBaseUrl) ? null : new RemoteService(remoteBaseUrl, PackageName);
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

        /// <summary>远端基础地址；未提供时为空字符串。下载器由它派生包体地址。</summary>
        public string RemoteBaseUrl => RemoteService == null ? string.Empty : RemoteService.BaseUrl;

        public BundleCache Cache { get; }

        /// <summary>本包独占的加载调度视图。</summary>
        public PriorityScheduler Scheduler { get; }

        public int ProviderCount => m_ProvidersByKey.Count;

        internal IAssetEngine Engine => m_Engine;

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
            var handle = new AssetHandle(address, priority);
            Attach(ShareKeyOf(address, ELoadKind.Asset, assetType),
                () => new AssetProvider(this, address, ELoadKind.Asset, assetType, priority), handle);
            return handle;
        }

        public SubAssetsHandle LoadSubAssetsAsync(string address, Type assetType, int priority)
        {
            var handle = new SubAssetsHandle(address, priority);
            Attach(ShareKeyOf(address, ELoadKind.SubAssets, assetType),
                () => new AssetProvider(this, address, ELoadKind.SubAssets, assetType, priority), handle);
            return handle;
        }

        public AllAssetsHandle LoadAllAssetsAsync(string address, int priority)
        {
            var handle = new AllAssetsHandle(address, priority);
            Attach(ShareKeyOf(address, ELoadKind.All, null),
                () => new AssetProvider(this, address, ELoadKind.All, null, priority), handle);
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

            long total = RemainingBytesOf(bundle, new HashSet<string>(StringComparer.Ordinal));
            if (entry.DependencyBundleIndices != null)
            {
                for (int i = 0; i < entry.DependencyBundleIndices.Count; i++)
                {
                    int index = entry.DependencyBundleIndices[i];
                    if (index < 0 || index >= Manifest.Bundles.Count)
                    {
                        continue;
                    }

                    total += RemainingBytesOf(
                        Manifest.Bundles[index], new HashSet<string>(StringComparer.Ordinal));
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
        /// 读取一个原生文件的字节：可写来源优先（已下载的新版盖住随包内置的旧版），缺失时回落只读来源。
        /// <para>
        /// 原生文件不经过 AssetBundle，没有包体与引擎请求，读到字节即完成。失败一律返回假并给出原因，
        /// 不抛异常——调用方（热更加载器）需要把「读不到」当成可处理的业务分支，而不是崩溃。
        /// </para>
        /// </summary>
        /// <param name="address">清单里登记的原生文件地址。</param>
        /// <param name="bytes">成功时为文件内容；失败时为 null。</param>
        /// <param name="error">失败原因；成功时为空字符串。</param>
        public bool TryReadRawFile(string address, out byte[] bytes, out string error)
        {
            bytes = null;
            error = string.Empty;

            if (!Manifest.TryGetRawFile(address, out RawFileEntry rawFile) || rawFile == null)
            {
                error = "原生文件地址不存在: " + address;
                return false;
            }

            FileAccessResult<byte[]> read = ReadRawFileBytes(rawFile.FileName);
            if (!read.Success || read.Value == null)
            {
                error = "原生文件读取失败（" + rawFile.FileName + "）："
                    + (string.IsNullOrEmpty(read.Error) ? "来源未返回字节" : read.Error);
                return false;
            }

            // CRC 为 0 表示清单没有记录：跳过校验，保持对旧产物的兼容。
            if (rawFile.FileCrc != 0u)
            {
                uint actual = Utility.CRC32.Compute(read.Value);
                if (actual != rawFile.FileCrc)
                {
                    error = "原生文件 CRC32 不符（" + rawFile.FileName + "）：期望 "
                        + rawFile.FileCrc.ToString("x8") + "，实际 " + actual.ToString("x8");
                    return false;
                }
            }

            bytes = read.Value;
            return true;
        }

        /// <summary>可写来源优先、只读来源兜底；两者都失败时返回最后一次失败原因。</summary>
        private FileAccessResult<byte[]> ReadRawFileBytes(string fileName)
        {
            IFileAccess writable = Cache.Writable;
            if (writable != null)
            {
                FileAccessResult<byte[]> fromWritable = writable.ReadAllBytes(fileName);
                if (fromWritable.Success && fromWritable.Value != null)
                {
                    return fromWritable;
                }
            }

            IFileAccess readOnly = Cache.ReadOnly;
            if (readOnly != null)
            {
                return readOnly.ReadAllBytes(fileName);
            }

            return FileAccessResult<byte[]>.Fail("没有可用的文件来源");
        }

        /// <summary>
        /// 清理缓存：按范围释放内存中的包体与资源、按需删除磁盘上不再被清单引用的包体文件。
        /// </summary>
        public ClearCacheOperation ClearCacheAsync(ECacheClearScope scope = ECacheClearScope.MemoryAndDisk)
        {
            var operation = new ClearCacheOperation(this, scope);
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

        /// <summary>该文件名是否仍被当前清单引用：清理磁盘时不能删掉在用的包体。</summary>
        internal bool IsFileNameInUse(string fileName)
        {
            if (string.IsNullOrEmpty(fileName) || Manifest == null)
            {
                return false;
            }

            var bundles = Manifest.Bundles;
            for (int i = 0; i < bundles.Count; i++)
            {
                BundleEntry bundle = bundles[i];
                if (bundle == null)
                {
                    continue;
                }

                if (string.Equals(bundle.GetFileName(Manifest.OutputNameStyle), fileName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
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

            // 全部句柄已失效：这里必须无条件释放本机包体。依赖边会让「引用计数归零」看起来不成立，
            // 依赖方已随包一起销毁，靠 ForceUnloadUnused 会把依赖包永久留在内存里。
            Cache.ReleaseAll();
        }

        /// <summary>同一复用键只创建一个提供者：第二个句柄共享它，不重复调用引擎加载接口。</summary>
        private void Attach(string shareKey, Func<ProviderBase> factory, HandleBase handle)
        {
            if (m_Destroyed)
            {
                handle.Invalidate("资源包已销毁");
                return;
            }
            if (m_ProvidersByKey.TryGetValue(shareKey, out ProviderBase existing) && !existing.IsDestroyed)
            {
                existing.AttachHandle(handle);
                return;
            }

            ProviderBase provider = factory();
            provider.ShareKey = shareKey;
            m_ProvidersByKey[shareKey] = provider;
            provider.AttachHandle(handle);
            provider.Provide();
        }

        private void ResolvePending()
        {
            // 复用缓冲区：宿主每帧调用，不能每帧 new 一个列表。
            m_ProviderBuffer.Clear();
            foreach (ProviderBase provider in m_ProvidersByKey.Values)
            {
                m_ProviderBuffer.Add(provider);
            }

            for (int i = 0; i < m_ProviderBuffer.Count; i++)
            {
                m_ProviderBuffer[i].RefreshProgress();
                m_ProviderBuffer[i].TryResolveRequest();
                if (m_ProviderBuffer[i].IsDestroyed
                    && m_ProvidersByKey.TryGetValue(m_ProviderBuffer[i].ShareKey, out var current)
                    && ReferenceEquals(current, m_ProviderBuffer[i]))
                {
                    m_ProvidersByKey.Remove(m_ProviderBuffer[i].ShareKey);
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
