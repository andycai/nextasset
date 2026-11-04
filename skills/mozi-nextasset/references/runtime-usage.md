# 运行时接入

所有类型在 `NextAsset.Loading` / `NextAsset.AsyncOperation` / `NextAsset.Download` / `NextAsset.FileAccess` 命名空间下。运行时程序集零外部引用，不依赖 UnityEditor。

## 三种模式

| 模式 | 来源组合 | 适用 |
|---|---|---|
| `EPackageMode.EditorSimulation` | `EditorAssetEngine` 直接按工程资产加载，不产生也不读取包体 | 编辑器内不打包调试 |
| `EPackageMode.Offline` | 只读内置目录 `StreamingAssets/NextAsset/<包名>` | 首包即完整包 |
| `EPackageMode.Online` | 内置目录 + 可写沙盒（平台运行时换成平台来源） | 需要远端更新 |

来源组合一律由 `FileAccessFactory.Create(EFileAccessMode, packageName, bridge, decryptor)` 装配，不要自己拼：

```csharp
FileAccessSet set = FileAccessFactory.Create(EFileAccessMode.Online, "core", PlatformBridgeSelector.Select());
```

`PlatformBridgeSelector.Select()` 在非微信/抖音/WebGL 运行时返回不可用桥接；`PackageInitializeOperation` 会把不可用桥接换成 `null`，保证桌面与编辑器走沙盒来源，所以调用方不必判断。

## 建包

三条路，别混用：

- **一站式**（首选）：`PackageBootstrapOperation(packageName, mode, options)` → `AsyncOperationSystem.Submit(...)` → `await`。联机模式自己走「版本 → 包哈希 → 清单」并建包；离线读内置产物；编辑器模拟要 `options.EditorSimulationManifestBytes`。成功后在 `.Package` 取包，远端地址落在 `package.RemoteBaseUrl`，下载器用 `package.CreateDownloaderFromTags(tags, concurrency, retries)`。
- **操作式**（清单字节已在手上时，带清单解密与完整性校验）：`PackageInitializeOperation(packageName, mode, manifestBytes, bridge, decryptor, settings, bundleDecryptor, payloadProvider, remoteBaseUrl)` → `AsyncOperationSystem.Submit(...)` → `await`。成功后在 `.Package` 取包。
- **直接式**（已有 `PackageManifest` 对象时）：`NextAssetSystem.CreatePackage(name, mode, manifest, readOnly, writable, engine, settings, bundleDecryptor, payloadProvider, remoteBaseUrl)`。同名包已存在时返回既有实例，不抛异常——要「同名就重建」得先 `DestroyPackage`。

联机模式不给 `remoteBaseUrl` 也能建包并加载本地已有包体，但建不出下载器（会显式拒绝并指名该字段）。

`LoadingSettings(unloadDelaySeconds, runtimeSettings)` 控制包体延迟卸载窗（默认 30s）与槽位/老化参数（`NextAssetSettings.Default` = 8 槽位 / 2 VIP / 1 磁盘槽，5s 老化间隔）。涉及时间的 API 都留了 `timeProvider` 参数（`Func<double>`），测试里用假时钟代替真实秒表。

读清单的常规做法（样例 `GamePackageBuilder.TryCreateOfflinePackage` 就是这么做的）：先读 `{包名}.version` 拿版本号，再读 `{包名}_{版本}.bytes` 交给 `ManifestDeserializer`。文件名一律走 `PackageFileNaming`，不要手写。

## 句柄

```csharp
AssetHandle      h1 = package.LoadAssetAsync(address, typeof(GameObject), priority);
SubAssetsHandle  h2 = package.LoadSubAssetsAsync(address, typeof(Sprite), priority);
AllAssetsHandle  h3 = package.LoadAllAssetsAsync(address, priority);
SceneHandle      h4 = package.LoadSceneAsync(address, LoadSceneMode.Additive, allowActivation: false, priority);
```

公共成员（`HandleBase`）：`Address`、`Status`、`Error`、`Progress`、`IsDone`、`IsSucceeded`、`IsFailed`、`IsReleased`、`IsValid`、`Release()`，以及 `GetAwaiter()`。

- `await handle` 返回 `HandleBase`（不是具体句柄类型）；失败也算完成，`await` 不会挂死。续体由包级 `Tick` 在置成功/失败那一刻唤醒。
- 轮询也行：`while (!handle.IsDone) await Task.Yield();`，但宿主必须有人推 `Tick`（默认自动驱动已在推）。
- `Release()` 幂等；重复释放不再减引用计数。`IsValid` = 未释放且成功。
- `AssetHandle.Instantiate(parent, worldPositionStays)` 同步实例化，`InstantiateAsync(...)` 返回 `AsyncOperationBase`，结果在 `.Result`。
- `SceneHandle`：`allowActivation: false` 时加载完不激活，调用方决定时机 `AllowActivation()`；`Unload()` 卸载并令句柄失效；`NotifySceneUnloaded()`（包级）会让缓存时间窗收紧为零。

预热与体量预估：`EnsureBundleAsync(address, priority)` 预载包与依赖包（走同一准入通道，无需额外推进）；`GetDownloadSize(address)` 返回该地址还差多少字节（含依赖包，本地无大小记录时整包计）。

## 远端更新

版本 → 清单 → 包体，三个都是 `RemoteRequestOperation`（自带重试 3 次、退避与 stall 超时）：

```csharp
var service = new RemoteService("https://cdn.example.com", "core");
var backend = new UnityWebDownloadBackend();          // 测试用 SimulatedDownloadBackend
FileAccessSet set = FileAccessFactory.Create(EFileAccessMode.Online, "core");

var version = new RemoteVersionOperation(service, backend);
version.Begin();
while (!version.IsDone) { version.Tick(); await Task.Yield(); }   // 或 AsyncOperationSystem.Submit + await
if (!version.IsSucceeded) { /* version.Error */ }
```

- `UpdateManifestOperation(service, version, backend, writable, decryptor, options)`：下载 `{包名}_{版本}.bytes`，校验 `ExpectedHash`（清单二进制 CRC32），成功后 `.Manifest` 有效且字节已落到 `ManifestFilePath`。
- `RemotePackageHashOperation`：只取 `{包名}_{版本}.hash`，用于「版本没变就跳过下载」。
- 包体下载用 `DownloaderOperation`：

```csharp
DownloaderOperation downloader = DownloaderOperation.FromTags(
    package.Manifest,                     // 或现有清单
    new[] { "critical" }, service, DownloadSettings.Default, backend, set.Writable,
    timeProvider: null, skipUpToDate: true, forceAll: false);

downloader.Begin();                       // 构造任务集合不自动开始
await downloader;                         // 也可订阅 ProgressChanged / ErrorReported / Completed
downloader.Statistics.Progress;           // 聚合进度；FailedBundles 列出失败包
```

`FromAssetAddresses(...)` 按地址选包（含依赖包）。`Pause/Resume/Cancel` 有单任务与全局两档；`Release(bundleName, requesterId)` 交给调用方管理引用计数。`DownloadSettings.Default` 的并发、VIP 保留槽、重试与 backoff 都可在构造时覆盖。

## 缓存与诊断

| 调用 | 作用 |
|---|---|
| `ClearCacheAsync(ECacheClearScope.Memory/Disk/MemoryAndDisk)` | 释放包体与已加载资源；只删「当前清单不再引用」的文件 |
| `UnloadUnusedAssetsAsync(maxLoopCount)` | 多轮 `Resources.UnloadUnusedAssets`，直到没有回收 |
| `ForceUnloadUnused()` | 跳过时间窗立即回收 |
| `NotifySceneUnloaded()` | 切场景后收紧时间窗 |
| `DumpState(failuresOnly)` | 包体/下载运行态文本转储，不含本机绝对路径；写工单贴这个 |
| `TryReadRawFile(address, out bytes, out error)` | 读 `RawFile` 策略登记的原生文件 |

包体在用的判据有两条：`ProviderCount > 0` **或** `DependentCount > 0`。依赖包自己没有提供者，只看提供者计数会把它提前卸载。

## 驱动

- 默认：什么都不用做。编辑器编辑态挂 `EditorApplication.update`，运行态创建隐藏 `DontDestroyOnLoad` 对象每帧 `Tick`。自动驱已生效时宿主再调 `NextAssetSystem.Tick()` 会给一次警告（同帧会推两次）。
- 自驱：调一次 `NextAssetSystem.ManualTick()` 接管（拆掉自动驱动），之后每帧自己调。
- 单包推进：`package.Tick()` 做「加载准入 → 消费完成请求 → 延迟卸载」；`AsyncOperationSystem.Tick()` 推全局操作队列。`NextAssetSystem.Tick()` 两者都推。
- 测试隔离：`NextAssetSystem.ResetAutoDriveForTests()`、`AsyncOperationSystem.ResetForTests()`。
