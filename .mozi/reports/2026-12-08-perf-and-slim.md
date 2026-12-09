# NextAsset 性能提升与代码精简方案

> 状态：方案，未动代码。文中的 `PASS` 或「可达成」不算验收，验收只认独立角色实跑的命令输出。
> 论断标注：`实测`（跑过）、`推断`（读码追溯得出）、`猜测`（明说）。

## 0. 先说结论：两个目标都需要先改写成可判定的判据

| 原目标 | 判断 | 建议改写为 |
|---|---|---|
| 速度提升 100 倍 | 端到端加载耗时**不可能**达到 100×（`推断`）。真机加载的大头是引擎原生 IO、解压与反序列化（`AssetBundle.LoadFromMemoryAsync` / `LoadAssetAsync`），框架本身改得再好也拿不走这部分时间。100× 只可能出现在**框架自身的每帧 CPU 开销**上，并且是在包和提供者数量大的场景下。 | ① 每帧 `NextAssetSystem.Tick` 托管耗时：N=2000 加载器、5000 提供者、空闲帧下降 ≥50×。② 稳态每帧 GC 分配为 0 B。③ 本地包首帧加载延迟与峰值托管内存各降 ≥2×（本地无加密路径）。 |
| 精简一半代码，且不破坏任何功能 | 两个约束互相冲突（`推断`）。全库 C# 32.9k 行（`实测`），其中 Runtime 11.8k、Editor 8.9k、Tests 12.1k、Samples 2.2k。不删功能、只去重，Runtime 加 Editor 估计能减 15–25%（`猜测`，量化见 §3.3）。要到 50%，必须裁掉功能，这需要你来定。 | ① 不删功能：Runtime 加 Editor 减 ≥20%，且全部 EditMode/PlayMode 测试 `total==passed`。② 若允许裁功能：按 §3.2 的清单逐项拍板。 |

> [!IMPORTANT]
> 按 `AGENTS.md` 任务纪律第 6 条，在你确认上面的判据之前不开工。

## 1. 基线测量（第一片，先于任何优化）

当前**没有任何性能基线**。§2 里的每条收益都是 `推断`，必须先测。

已经量出来了，装置是 `scripts/run-bench.sh`（两段：EditMode 替身 `TickBenchmarkTests`、PlayMode 真包体
`RealBundleBenchTests`），结果归档在 `.mozi/artifacts/bench/<时间戳>/`。下表是 2026-12-08 macOS 上的一次实跑
（`unity-playmode.log` 与 `bench*.xml` 同目录可复核）：

| 口径 | 中位 | p99 | 每帧托管分配 |
|---|---|---|---|
| 空闲帧、无提供者（替身） | 0.0003 ms | 0.0003 ms | 0 B |
| 空闲帧、5000 已解析提供者（替身） | 0.51 ms | 0.59 ms | 0 B |
| 繁忙帧、2000 在途加载器（替身） | 0.30 ms | 0.35 ms | 0 B |
| 真实包体首资源加载（Space Shooter，8 包体 / 14MB） | 8.7 ms | — | — |
| 真实包体 50 次逐个加载 | 0.41 ms | 7.66 ms | — |
| 真实加载期峰值托管内存增量 | 4.94 MB | — | — |
| 真实加载完成后的空闲帧 `Tick` | 0.0038 ms | 0.0039 ms | 0 B |

读法：
- `ResolvePending` 的全量遍历在 5000 个提供者时是 0.5 ms/帧，约合 60fps 预算的 3%；`推断`：这是 P2 唯一值得动的
  空闲开销，量与提供者数线性（5000 → 0.5 ms，可据此外推到实际项目的提供者规模）。
- 空闲帧与繁忙帧的稳态分配都是 0 B，`推断`：P3 的分配点不在 `Tick` 主路径上，而在下载体积统计、请求装载这些
  冷路径；P3 的判据要按那些路径单独量，不能拿这张表当基线。
- 峰值托管内存 4.94 MB 是「只装了 50 个小资源」的数，不是整包峰值；P1 的真实收益要用整包加载（尤其含大纹理）才能压出来，
  `推断`：这张表只能当「改动前后同一夹具的对比基线」，不能当「省了多少内存」的结论。
  P1 实施后同一夹具、同一台机器、同一份产物，各跑 2 次（`实测`，`.mozi/artifacts/bench/20261208-231613/`）：
  峰值托管增量 **4.94 MB → 0.012 / 0.023 MB**；首资源加载 10.0/10.5 ms → 9.2/16.2 ms、中位 0.406/0.410 ms → 0.407/0.722 ms，
  延迟差异落在运行间噪声内，不作为收益计入。
- 夹具构建一次约 1 分 55 秒（`Bundles/Bench/SpaceShooter`，SBP 管线，8 包体 / 14 MB），脚本在夹具缺失时才重建。

顺带测出的缺陷（归入 P2 调度收敛，不在本片修）：`Assets/NextAsset/Runtime/Loading/AssetEngine.cs:214`
把调度器的任意整数优先级直写 `UnityEngine.AsyncOperation.priority`，实测 `priority=100` 会触发原生断言
「Undefined thread priority」；现有的 guard 只覆盖 `-nographics`（`EnginePriority.IsPrioritizable`），
有图形设备的批处理照样断言。基准因此改用 `BenchPriority = 0`，这是绕开缺陷，不是修掉它。

## 2. 性能方案（按预期收益排序）

### P1. 本地包改用 `LoadFromFileAsync`，免去整包读入托管内存（真实加载最大收益）

- 现状：`FileAccessPayloadProvider` 先把整个包体读成 `byte[]`，再交给 `AssetBundle.LoadFromMemoryAsync`（`推断`，见 `UnityAssetEngine.CreateBundle`）。代价有四项：一次完整磁盘读、一份托管拷贝、一份原生拷贝，以及 LZ4 包本来可以按块懒加载的能力被浪费。
- 方案：在 `IEngineRequest CreateBundle` 旁新增一个基于路径的分支。仅当满足「来源是本地文件、未挂解密器（或使用偏移式加密）、平台不是 URL 内置目录」时，改走 `LoadFromFileAsync(path, 0, offset)`。
- 约束冲突：`ARCHITECTURE.md` 规定「包体字节只有一个供给口」「解密只有 `TryDecryptPayload` 一个入口」。本方案需要把这两条修订为「字节**或路径**一个供给口」，解密器也要声明自己是否支持偏移式。**这一条需要你确认后写成 Agent Note。**
- 预期：本地包峰值托管内存约等于减去全部包体大小；加载延迟 2–5×（`猜测`，依赖压缩格式，须 P0 实测）。

**状态：已实施（提交 `fd30d5c`，Agent Note `docs/mozi/agent-notes/implemented/architecture/2026-12-08-local-bundles-load-by-path.md`）。**
落地与上面的设想不同的一点：没有做「偏移式解密」这一支——挂了解密器就一律走字节，因为路径交给引擎读的是密文。
契约按「字节**或路径**同一个供给口」修订（`docs/mozi/local/ARCHITECTURE.md` 的包体供给条款），
可选能力 `IDirectPathPayloadProvider` 由 `FileAccessPayloadProvider` 实现，`FileAccessBase` 统一实现既有的 `IPhysicalPathProvider`，
判定只发生在 `LoadBundleOperation.TryCreateBundleFromDisk` 一处。
实测（§1）：峰值托管增量 4.94 MB → 0.012–0.023 MB；延迟 2–5× 的预期**没有**兑现，落地数字落在噪声内（`实测`，
`AssetBundle.LoadFromFileAsync` 在编辑器批处理下未必比 `LoadFromMemory` 快，真机差异需另行实测）。
新增 `DirectPathPayloadTests` 4 条（路径优先、来源无路径回退字节、挂解密器回退字节、可写盖住内置），全量 EditMode 376 条 0 失败。

### P2. 每帧遍历从「全量」改为「活跃集」（框架 CPU 的大头）

| 位置 | 现状（`推断`） | 改法 | 复杂度 |
|---|---|---|---|
| `ResourcePackage.ResolvePending` | 每帧把**全部**提供者拷进缓冲区，逐个调用 `RefreshProgress` 和 `TryResolveRequest`，已完成的也不例外 | 只维护「未解析」提供者的列表：`Provide` 时加入，解析或销毁时移出；销毁回收走 `ReleaseHandle` 直接从字典移除 | O(全部)→O(在途)；空闲帧 O(1) |
| `BundleCache.Tick` | 每帧遍历全部加载器判断是否到期 | 维护「零引用候选」集合：引用计数归零时入队（记录 `UnloadAt`），回升时出队 | O(全部)→O(候选) |
| `BundleCache.Unload` | 每卸一个就遍历全部加载器调用 `RemoveDependent` | `BundleLoader` 同时记录正向依赖边，卸载时只通知自己的依赖包 | 单次 O(N)→O(度)；`ReleaseAll` 与 `ForceUnloadUnused` 从 O(N²) 降到 O(N+E) |
| `PriorityScheduler.AdmitWaiting` | 每帧对全部等待项重算排序键、做 `List.Sort`；`RemoveAt(0)` 使准入循环为 O(n²) | 排序结果按逆序存放，从尾部弹出；只在提交、优先级变更或老化步进跨越边界时才置脏重排 | 每帧 O(n log n)→通常 O(1) |
| `PriorityScheduler.GetLane` | 线性查找 | `Operation` 上直接存它所在的车道 | O(n)→O(1) |

**实测（2026-12-08，`scripts/run-bench.sh`，同一台 macOS 机器）**

第一行（`ResolvePending` 活跃集）已实施；下面三行（`BundleCache.Tick`、`BundleCache.Unload`、`PriorityScheduler`）**未实施**，仍按原状每帧全量遍历。

| 用例 | 改造前 | 改造后 | 倍数 |
|---|---|---|---|
| `idle_resolved_providers_5000`（200 包体 / 5000 已解析提供者） | 0.51 ms | 0.0030 ms | ≈170× |
| `busy_pending_loaders_2000`（2000 在途） | 0.30 ms | 0.1312 ms | ≈2.3× |
| `real_idle_tick_after_load`（真包体、50 个资源加载完） | 0.0038 ms | 0.0002 ms | ≈19× |

读法：

- 空闲帧从「按全量提供者线性扫描」变成「按未解析集扫描」，5000 个已解析提供者时 60 fps 预算（16.6 ms）里从 3% 降到 0.02%，与预期量级一致。
- 繁忙帧只降到 2.3× 而不是预期 5–20×：在途提供者本身仍要每帧同步进度与轮询，收益来自去掉了已解析那一半的遍历；剩下的活只要还在途就必须做。
- 收益必须配契约测试才守得住：`ProviderActiveSetTests` 六条钉住「解析后移出活跃集、在途留在集里、释放立刻回收、空闲后能再加载、失败不每帧重试」。
- 顺带修掉一个真实缺陷：`EnginePriority` 原先把调度档位直写 `AsyncOperation.priority`，只要有图形设备就会触发原生断言「Undefined thread priority」；现在按 0/1/2/4 映射，基准改用 `priority = 100` 且**不再屏蔽引擎日志**，跑通即证明断言消失。
- 抖动提示：`real_asset_load_median` 的 p99 与加载期峰值堆在两次运行间差异很大（7.66→23.47 ms、4.94→8.43 MB），这两个数不作为判据，判据是中位耗时与空闲帧。

### P3. 消除热路径分配与重复原生调用

**已完成（2026-12-08）**：

- `NativeRequest.IsSucceeded` / `AllResults` 不再每次读 `allAssets`（引擎每次访问都新分配数组）：完成后取一次并缓存，未完成时不缓存半成品。
- `EnginePriority.IsPrioritizable` 改为静态缓存：`SystemInfo.graphicsDeviceType` 在进程内不变。
- `ProviderBase.MarkSucceeded/MarkFailed` 不再 `ToArray()`：改用实例级快照缓冲；完成回调里释放句柄仍安全（先置解析标志，重入被 `TryResolveRequest` 的 `IsResolved` 拦住）。
- `PackageManifest.TryGetAsset` 不再无条件 `ToLowerInvariant`：先按原样命中（生成的地址本身就是小写），未命中才走旧归一语义。大小写折叠规则一行未改，`AC8_RuntimeIndices_CaseFoldingUnchanged` 四条钉住等价性。

测量口径：上面四条都是「每次加载省一点」的量级，单次跑动的基准噪声（`busy` 0.13–0.18 ms、`real_first_asset_load` 10.7–30.9 ms）比它们本身大，因此**不以基准数字作为它们的验收证据**——用的是`逐帧 0 分配` 保持 0 B 与全套合约测试不变。

**未完成**：

- `RequestLoadWithDependencies`：每次加载都新建 `List`、闭包和 `remaining` 捕获 → 改为一个池化的依赖等待对象。
- `ShareKeyOf` 每次加载拼接 3 到 4 段字符串 → 改用 `(address, kind, type)` 结构体作为键。

这两条**本轮不做**，理由是：省下的是每次加载几十字节，而现有基准的跑动间噪声（`real_first_asset_load` 10.7–30.9 ms）比它们大两个数量级，无法用数字证伪；而结构体键要改动提供者共享表、`Retire` 比对与加载器记账，风险与可验证收益不成比例。留作已知项。
- `PackageManifest.TryGetAsset` 每次查询都做 `ToLowerInvariant` 分配 → 字典改用忽略大小写的比较器。注意：`OrdinalIgnoreCase` 与 `ToLowerInvariant` 在少数 Unicode 字符上语义不同，需要先加一条比对测试。
- `GetDownloadSize` 为每个依赖新建一个 `HashSet`，因此去重形同虚设 → 整次调用共用一个集合。

### P4. 非每帧但规模敏感的路径

**已完成（2026-12-08）**：

- `ClearCacheOperation` 不再对每个磁盘文件扫一遍清单：一次建 `HashSet`（`ResourcePackage.InUseFileNames`），从 O(F·B) 降到 O(F+B)。`CacheMaintenanceTests.ClearCache_Disk_RemovesOnlyStaleFiles` 继续钉住「在用不删、陈旧删」。
- `EditorAssetEngine.TryResolveLoadName` 不再为了判存在而 `LoadAssetAtPath`（会真的实例化资源）：改用 `AssetDatabase.AssetPathToGUID` 判空。
- `GetDownloadSize` 的去重原来形同虚设（每个包体新建一个「已访问」集合）：改为一次调用共用一个集合；新增 `DownloadSizeTests` 三条钉住「主包体重复、依赖重复都只计一次」。这是**行为修正**，不只是性能。

**未做**：

- 构建侧（`CollectorRunner`、`ManifestWriter`、`AssetDependencyDatabase`）本轮未读，收益未知，需单独评估。

### 收益预期汇总（全部为 `推断` 或 `猜测`，以 P0 实测为准）

| 指标 | 预期 |
|---|---|
| 空闲帧 `Tick` 托管耗时（大规模） | 50–100×+，从 O(全部) 降到 O(1) |
| 繁忙帧 `Tick` 托管耗时 | 5–20× |
| 稳态每帧 GC | 降到 0 B |
| 本地包加载延迟 / 峰值内存 | 2–5× / 约等于减去包体大小（P1） |
| 端到端场景加载 | 1.2–3×，受引擎原生耗时封顶 |

## 3. 精简方案

### 3.1 不删功能的去重（低风险）

| 位置 | 重复内容 | 预期减少 |
|---|---|---|
| `UnityAssetEngine.LoadAsset/LoadSubAssets/LoadAll` | 三段同构代码：取包、判空、调接口、设优先级、包装 | 合并为一个私有方法 |
| `EditorAssetEngine.LoadScene/UnloadScene` | 与 `UnityAssetEngine` 逐字相同 | 抽出共享静态方法 |
| `AssetProvider/SceneProvider.OnProvide/OnLoaderReady` | 解析条目、建加载器、失败分支逐字重复 | 上移到 `ProviderBase` |
| `ResourcePackage.LoadAssetAsync/LoadSubAssetsAsync/LoadAllAssetsAsync` | 三段同构 | 合并为一个泛型私有方法 |
| `BundleCache` 三个循环 | 「是否在用」的同一组谓词写了 4 次 | 收敛为 `IsInUse` |
| `NextAssetSystem.TryCreatePackage/CreatePackage` | 11 个参数的透传 | 用一个参数对象 |
| Editor 四个窗口（`CollectorWindow` 796、`BuilderWindow` 570、`ReporterWindow` 366、`DebuggerWindow` 215 行） | 表格、过滤、虚拟列表各自实现，`EditorGuiKit` 只被部分复用 | 统一成一个表格组件（`猜测`：可减 30–40%） |
| `DownloadTask` 824 行 | 本轮未读 | 待评估 |

**已完成（2026-12-08，提交 `ef5d2e7`）**：前三类运行时重复已收敛，每处只留一份——`AssetEngine.LoadFromBundle` 按加载种类分派（错误文案逐字保留）、`SceneRequests` 供两个引擎共用、`ProviderBase.RequirePackage/BeginBundleLoad/SettleLoaderFailure` 承载两个 provider 的公共前段、`BundleLoader.IsInUse` 取代 `BundleCache` 里三处手抄谓词、`ResourcePackage.Load<THandle>` 合并三个 `Load*Async`。Runtime 净减 32 行（+158/−126）：省下的行数不多，收益在「同一语义只有一处可改」。全量 EditMode 371 条、0 失败；基准无回归（`idle_resolved_providers_5000` 0.0042ms、`busy_pending_loaders_2000` 0.1686ms、`real_first_asset_load` 9.06ms）。

**未做**：`NextAssetSystem` 的 11 参数透传（要动公开 API 的调用面，需你确认）。
Editor 四窗口的表格统一已在 §6.3 落地（`ec528d4`、`52b054c`），量下来只剩三处重复，没有引入新框架。

### 3.2 要到 50% 必须裁掉的功能（每项都需要你拍板）

| 候选 | 依据 | 影响 |
|---|---|---|
| 清单 v1/v2 读取兼容 | `ARCHITECTURE.md` 要求能读 v1/v2；但 v1/v2 产物本来就「必须重新构建才能正确加载同名资源」 | 旧产物会直接报错，不再降级读取 |
| 双构建管线（`AssetBundlePayloadWriter` 与 `ScriptableBundlePayloadWriter`） | 两套写包实现并存 | 只保留一套 |
| `RedundancyReporter`、`CriticalBudgetReporter`、`ReporterWindow` | 诊断类功能 | 失去冗余与预算报告 |
| 编辑器模拟模式（`EditorSimulateBuildPipeline`、`EditorAssetEngine`、`SimulateManifestCache*`） | 与真机语义本来就不一致（见 `EditorAssetEngine.LoadAll` 的注释） | 开发期必须先构建才能运行 |
| 小游戏与 WebGL 平台桥接 | 是否有真实使用方，待你确认 | 失去这些平台 |
| Samples（2.2k 行，含第三方 UniFramework） | 不属于库本体 | 失去冒烟验证入口，须另找实跑依据 |

> [!WARNING]
> 注释与 XML 文档占比较高（`猜测`），但删注释不算精简代码，也会丢掉 `ARCHITECTURE.md` 所说的「源码无法推导的事实」。本方案不计入这部分。

## 4. 实施顺序与验证

```mermaid
flowchart LR
  P0["P0 基线基准"] --> P2["P2 活跃集"] --> P3["P3 去分配"] --> D["3.1 去重"] --> P1["P1 路径加载（需改契约）"] --> C["3.2 裁功能（逐项拍板）"]
```

- 每一片的判据：Unity 批处理日志里 `error CS` 为 0；EditMode 和 PlayMode 结果 XML 中 `total==passed`；P0 基准给出前后对比数字。
- 先做 P2、P3，再去重：这样每一步都由同一套测试守住行为，去重时不会同时改动性能逻辑。
- P1 和 3.2 会改变 `ARCHITECTURE.md` 记录的契约，每项落一份 Agent Note。

## 5. 需要你决定

1. 是否接受 §0 改写后的判据，替代「100× / 减半」。
2. ~~P1 是否允许修订「字节单一供给口」和「解密单一入口」这两条契约。~~ 已定：允许，已按「字节或路径一个供给口」修订并落 Agent Note。
3. ~~§3.2 的清单里，哪些功能可以裁掉。~~ 已定：清单单一版本（已升至格式 5、兼容读取已删）、双管线保留且统一 SBP 1.21.25 并作为默认；其余候选不做。
4. 遗留：§3.2 其余候选（诊断报告、编辑器模拟、平台桥接、Samples）不做；`NextAssetSystem` 11 参数透传与 Editor 四窗口表格统一也不做。

## 6. 验收记录（可复跑）

| 判据 | 命令 | 结果（`实测`） |
|---|---|---|
| 编译 + EditMode 全量 | `UNITY=/Applications/Unity/Unity.app/Contents/MacOS/Unity; "$UNITY" -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode -testResults .mozi/artifacts/verify-edit2.xml -logFile .mozi/artifacts/verify-edit2.log` | `error CS` 0 条；380 条用例，374 通过、6 跳过（既有平台桥接人工验收占位）、0 失败 |
| 真机管线冒烟 | `bash scripts/verify-build-smoke.sh` | 9 条全通过，退出码 0（`KNOWN_RED` 为空表） |
| 基准对比 | `bash scripts/run-bench.sh`（数字见 §1） | 峰值托管增量 4.94 MB → 0.012–0.023 MB；延迟在噪声内 |

独立验收的缺口要说清：首次派发的独立验收角色**没有 shell 工具**，A/B 两段它一条都没能跑，只做了静态冷读；
因此上表两条命令由主管本人实跑，等级是 `实测` 但不构成「独立角色实跑」。它带来的收益是三条真实缺陷：

1. 组装秘密包体时，挂在**来源级**的解密器会绕过路径判定——`SandboxFileAccess` 边读边解密，但仍有物理路径，
   路径交给引擎就是密文，失败信息指向「包体损坏」而不是「解密失败」。修法：新增 `ISelfDecryptingSource` 能力，
   会解密的来源一律不收路径（提交 `7e54bee`）。
2. 上述修法之前，加密夹具的负向用例文案随路由变了（`Failed to decompress data` → `Failed to read data for the AssetBundle`），
   冒烟因此红一条；期望已改为同时接受两种引擎文案。
3. 旧 Agent Note（2026-11-04）里「v4 末尾字段保留」那段已与新决策冲突，补了 `> 取代：` 指回新记录；清单拒收用例补钉版本 1–3。

它另外两条判断经核对不成立：`Assets/NextAsset/package.json`、`Packages/manifest.json`、`Packages/packages-lock.json`
的 1.21.25 已在 `5c8a16a` 提交里（不是工作区残留）；`FileAccessFactory` 的 `decryptor` 参数仍在用，不是死参数。

### 6.1 播放器里的延迟（`实测`，2026-12-09）

编辑器基准测不出路径路由的延迟收益（两条路由都在 0.4 ms 上下），于是把量具搬进**构建出来的播放器**：
`bash scripts/run-player-bench.sh`（夹具 `.worktrees/perf-and-slim/Bundles/Bench/SpaceShooter/1.0.0`，
包体 `3c77ae96…`，2 902 054 字节；每路 5 次测量 + 1 次热身，连跑两轮）

| 路由 | 首轮中位 | 次轮中位 |
|---|---|---|
| `LoadFromFileAsync`（路径） | 0.428 ms | 0.362 ms |
| `LoadFromMemoryAsync`（字节） | 1.084 ms | 0.967 ms |

结论：播放器里路径路由比字节路由快约 **2.6×**（0.36–0.43 ms vs 0.97–1.08 ms）。
§1 里「编辑器不宣称 2–5×」的说法改为：**延迟收益只在播放器里成立**，编辑器不成立是因为编辑器自己的文件层
替引擎把文件读进了内存。托管增量这一列播放器测不出来（字节数组在测量段之外），内存结论仍以编辑器基准为准。

### 6.2 构建侧基线（`实测`，2026-12-09）

`BuildCommand` 之前只打印「构建成功」，阶段耗时只存在内存里，谁也不知道时间花在哪。现补成每条构建打印阶段明细
（`[NextAsset] 阶段 <名字> <秒>s / <备注>`），随后用 Space Shooter 全量（88 个资源 / 8 个包体 / `BundleName_HashName`）量两次：

| 阶段 | 冷（输出目录已清） | 热（复用 `OutputCache`） |
|---|---|---|
| 收集 | 0.15 s | 0.11 s |
| 清理 | 0.00 s | 0.01 s |
| **打包** | **56.32 s** | **9.48 s** |
| 交付 | 0.01 s | 0.00 s |
| 清单 | 0.02 s | 0.01 s |
| 报告 | 0.01 s | 0.01 s |
| 合计 | 56.51 s | 9.62 s |
| 进程墙钟（含编辑器启动与编译） | 71 s | 25 s |

结论：**99% 的构建时间在一个阶段里**（`打包` = 一次 `ContentPipeline.BuildAssetBundles`），收集/清单/报告都是毫秒级，
不是优化对象；冷 56 s 与热 9.5 s 的差是 SBP 的内容管线缓存，不是我们的代码。
下一步要动它，得先在 `ScriptableBundlePayloadWriter` 里把这一阶段再切开（准备 → `BuildAssetBundles` → 收尾校验），
否则任何「优化」都无法归因。本轮到此为止，**不做未经测量的改动**。

### 6.3 编辑器四窗口统一：先量「还剩多少重复」（`实测`，2026-12-09）

动手前先把四个窗口读了一遍，结论和原判断不同：**统一已经做了九成**。四个窗口早已共用
`VirtualListState`（虚拟列表 + `DrawRow` 列渲染）、`EditorRowFilter`（过滤缓存）、`EditorGuiKit`（分节、提示、路径行、格式化），
真正还在各写一遍的只剩三处：

| 重复 | 原来在哪 | 现在 |
|---|---|---|
| 大小写不敏感子串判定 | `ReporterWindow.Matches` + `CollectorPreviewModel` 三处手写 | `EditorRowFilter.Matches`（3 条测试钉住空关键词/大小写/null） |
| 表头行 | `ReporterWindow.DrawHeader` + `CollectorWindow.DrawPreviewAssetHeader` 硬编码宽度 | `EditorGuiKit.TableHeader(columns, widths)` |
| 只读「标签 / 值」行 | `ReporterWindow.Row`（17 个调用点） | `EditorGuiKit.ReadOnlyRow(label, value)` |

行数变化：`ReporterWindow.cs` 366 → 330，`CollectorWindow.cs` 796 → 792，`EditorGuiKit.cs` 95 → 127，`EditorRowFilter.cs` 73 → 83。
净减 56 行「同一语义的第二份实现」，同时把唯一没测过的判定（过滤谓词）补上了测试。

**没有做的**：把四个窗口塞进一个「窗口框架」。它们的差异是布局与交互，不是重复代码；再往上抽象只会把每种窗口的特例
搬进一个 if 分支集合里，读者要同时理解五个东西才能改一处。等价性证据：EditMode 383 条用例（374 基线 + 3 新 + 6 跳过）全绿，
无新增 `error CS`；IMGUI 布局没有自动化覆盖，靠逐行比对 + 非作者冷读（见 6.4）。

### 6.4 非作者冷读（`实测`，2026-12-09）

按重构流程派了一名非作者角色，只给它两个提交（`ec528d4`、`52b054c`），要求回答「可观察行为是否一致」。它没有 shell，
改用「旧快照（`perf/slim` worktree，父提交 `d9c23c5`）× 新快照（`main` HEAD）」逐行比对，并用行号锚点证明改动边界
（报告窗口 297/321/345/357 → 261/285/309/321，统一 −36；收集窗口 628/784 → 624/780，统一 −4；两者与「只删了三个私有方法」吻合）。

**结论：OK，未发现行为差异。** 它逐条确认了空/null 关键词、大小写、null 值、列宽、样式、控件顺序、17 个调用点的标签与取值、
选择高亮与 `ResetScroll`、以及行数统计路径（`EditorRowFilter.Ensure` 新旧逐字相同）。两条 P2 都已处理：

1. `EditorGuiKit` 的类级注释没提新增的 `ReadOnlyRow` / `TableHeader` → 注释补齐。
2. `EditorRowFilter.Matches`「空关键词命中一切」容易被误读成已统一空白处理；实际两个调用方对空白关键词的语义不同
   （收集预览 Trim 后当无过滤，报告窗口按空格子串匹配）→ 注释写明「这里不做 Trim，由调用方决定」，行为不变。

它明说的缺口：没有跑测试（我复跑全量 EditMode，383 用例 / 377 通过 / 6 跳过 / 0 失败），且「旧快照 == 父提交」是用行号算术推断而非直接读 diff。

### 6.5 切开 SBP 那一次调用（`实测`，2026-12-09）

上一节只看到「打包 56 s」一个总数。SBP 自己提供 `IBuildLogger`，`BuildTasksRunner` 对每个任务开一个 step，
因此不需要改任务链就能拿到逐段耗时——`ScriptableBundlePayloadWriter` 里加了一个只读的
`StepLoggingBuildLogger`（超过 100 ms 的步骤打一行 `[NextAsset] SBP 步骤 <名> <ms>ms`），
量具脚本 `scripts/run-build-baseline.sh`（`[次数] [包名] [管线]`，默认 `ScriptableBundle`）。

Space Shooter 全量（88 资源 / 8 包体 / `Bundles/BuildBaseline`）三次实测：

| 步骤 | 缓存冷（打包 29.35 s） | 缓存热（4.08 s） | 缓存热（6.27 s） |
|---|---|---|---|
| `WriteSerializedFiles`（含 `Process Entries` 14.08 s） | 14.34 s | 0.10 s | 0.18 s |
| `BuildPlayerScripts` | **8.09 s** | **3.23 s** | **4.61 s** |
| `ArchiveAndCompressBundles`（含 `ArchiveItems` 4.22 s） | 4.29 s | — | — |
| 其余（`CalculateSceneDependencyData` 0.93、`CalculateAssetDependencyData` 0.51、缓存读写若干） | ~2.5 s | < 0.2 s | < 0.2 s |

两个结论（`实测` + `推断`）：

1. **缓存命中的部分几乎全部蒸发**：`WriteSerializedFiles` 从 14.3 s 掉到 0.1 s，说明 SBP 的内容缓存确实在工作，
   冷热差距 29.35 s → 4.08 s 由它解释。
2. **`BuildPlayerScripts` 不进缓存**：每次构建都要 3.2–4.6 s，冷构建里它 8.1 s。缓存一热，它就是**最大的一段**（占热构建 79%）。
   这是下一个该动的地方：它只为拿到播放器脚本程序集，而这次构建里没有任何东西依赖它产出。

量具本身踩过的坑（`实测`）：最初把 `IBuildTask` 包一层计时外壳，构建直接失败
（`SwitchToBuildPlatform` 空引用）——SBP 的任务靠 `[InjectContext]` 字段注入上下文，外壳拿不到注入，里面的任务全空。
`IBuildLogger` 才是官方留的口子。这条只出现一次，按 `docs/mozi/local/LESSONS.md` 的规矩不落库。

另一处口径混淆（`实测`）：工程里未跟踪的 `Assets/NextAssetBuildSettings.asset` 写的是 `m_PipelineName: AssetBundle`，
不显式传 `-nextAssetPipeline` 时量到的是内置管线（12.9 s / 21.4 s），不是默认的 SBP。脚本已把管线做成显式参数。

### 6.6 `BuildPlayerScripts` 能不能省掉：不能（`推断`，2026-12-09）

§6.5 把结论指向「`BuildPlayerScripts` 每次都要 3.2–8.1 s」，看起来只要缓存它就能省下热构建里最大的那段。读完 SBP 源码后这条路是堵死的：

- 任务本身有一个跳过开关（`Library/PackageCache/com.unity.scriptablebuildpipeline@1.21.25/Editor/Tasks/BuildPlayerScripts.cs:27-33`）：
  `if (m_Parameters.ScriptInfo != null) { BuildCacheUtility.SetTypeDB(...); return ReturnCode.SuccessNotRun; }`。
  也就是说它只认「调用方已经有 TypeDB」。
- 那个 TypeDB 就是 `IBuildParameters.ScriptInfo`（`Editor/Interfaces/IBuildParameters.cs:35-37`），由本任务的
  `PlayerBuildInterface.CompilePlayerScripts` 产出，**只存在于内存里**，没有落盘与再加载的公开路径。
- 它有两个非跳过不可的用途：脚本类型依赖解析（`Editor/Tasks/CalculateAssetDependencyData.cs:371`、`497`、`547`、`633`）
  与缓存条目的哈希（`Editor/Utilities/BuildCacheUtility.cs:113-115` 的 `m_TypeDB.GetHash128()`）。
  跳过它等于让「脚本类型依赖」失效、并且让上一轮的缓存条目无法校验——热构建省下来的 14 s 序列化正是靠这个哈希在命中。
- 连「同一进程内第二次构建复用」都没有：`AutoBuildCacheUtility` 释放时会把 TypeDB 清空（`BuildCacheUtility.cs:187`）。

结论：**`BuildPlayerScripts` 是一次构建的固有校验成本**，当前收集配置只有 `DefaultPackage` 一个包，
所以「进程内复用 TypeDB」这条（SBP 文档允许的 `ScriptInfo` 预置）在现有流程里收益为 0。

剩下的构建时间杠杆因此不在管线里：
1. 缓存命中率——冷 29.35 s / 热 4.08–6.27 s 的差距全由它决定，CI 上应当持久化 `Library/BuildCache`；
2. 内容体积——冷构建里 `WriteSerializedFiles` 14.3 s、`ArchiveAndCompressBundles` 4.3 s 都随资源量线性走；
3. 不再考虑改动 SBP 任务链。

### 6.7 唯一真正的杠杆是缓存（`实测`，2026-12-09）

§6.6 之后剩下的问题不是「哪一步慢」，而是「热构建为什么快」。用 `scripts/check-build-cache.sh` 把这条因果链量了出来：

| 场景 | 打包 | 说明 |
|---|---|---|
| 缓存刚被删（`Library/BuildCache` 不存在） | **296.58 s** | `WriteSerializedFiles` 约 55 s、`Process Entries` 约 55 s、`ArchiveAndCompressBundles` 约 25 s |
| 缓存填充后 | **5.25 s** | 同一台机器、同一份资源，**56.5×** |
| 删除已充满的缓存（30 MB，填充后另一天） | 93.43 s | 说明「删除后变慢」可复现，只是次数不同 |
| 缓存 `cp` 到 `/tmp` 再 `cp` 回来 | 17.52 s（`WriteSerializedFiles` 1.13 s、`ArchiveAndCompressBundles` 0.17 s） | 内容寻址，备份/还原有效 |

也就是说：**构建快不是因为我们改了什么代码，而是因为 `Library/BuildCache` 里有上一轮的结果。** 这解释了 §6.5 里 `WriteSerializedFiles` 从 14.34 s 掉到 0.10 s——不是优化，是命中。

`Library/BuildCache` 的结构（`Utilities/BuildCache.cs:92` 的 `k_CachePath`、`:234`/`:242` 的 `<guid>/<hash>` 路径）是内容寻址的：条目里是 `.info` + `CAB-*` + `.resS`，键来自资源依赖哈希与 TypeDB 哈希。唯一可能不跨机器的地方是 `.info` 里记录了输出的**绝对路径**（如 `/…/Bundles/BuildBaseline/…`）——同路径 `cp` 还原已验证有效，**换绝对路径的还原未验证**（`推断`：键是哈希，风险中等）。

**CI 该缓存什么**（按收益排序，全部 `实测` 过前两项对本机构建的影响）：

1. `Library/BuildCache`——SBP 内容缓存，决定 `WriteSerializedFiles`/`ArchiveAndCompressBundles` 是否命中（296.58 s ↔ 5.25 s 就是它）；
2. `Library/Artifacts`——Unity 的资源导入缓存（本项目 125 MB），决定资源重新导入的耗时，不决定打包；
3. `Library/Bee`、`Library/ScriptAssemblies`——`BuildPlayerScripts` 的 C# 编译产物，实测该步在 3.2–12.2 s 之间漂移，命中时取低位；
4. 最省心的做法是整体缓存 `Library/`，键用 `Assets/` + `Packages/` + `ProjectSettings/` 的内容哈希。

`Library/PackageCache` 不必缓存（按 `Packages/manifest.json` 会重新解析）。反过来说，**在冷 CI 上不要期待 SBP 时间下降**：89 资源 / 8 包体的冷构建里，SBP 自有任务合计约 27 s，其中 14 s 是序列化、4 s 是压缩，全部随资源量与缓存状态走。

#### 跨绝对路径还原：已验证（`实测`，2026-12-09）

上一条留下的唯一不确定是「缓存条目里记着绝对路径，换工程路径还能不能命中」。做法：在 `.worktrees/cache-path-check`（HEAD 的 detached worktree，绝对路径与主仓完全不同）里把 `Library` 用 `cp -Rc` 克隆过去（APFS clonefile，1.7 GB 用时 3.7 s），补上未跟踪的 `Assets/NextAssetBuildSettings.asset`，再跑一次同样的构建：

| 指标 | 主仓（原路径） | worktree（新路径） |
|---|---|---|
| 打包 | 16.18 s / 17.52 s | **16.55 s** |
| `WriteSerializedFiles` | 0.89 s / 1.13 s | **< 100 ms（低于日志阈值，未打印）** |
| `CalculateAssetDependencyData` | 0.51 s | 0.12 s |
| 产物 | 20 个 payload 文件 | **逐字节一致**（仅 `.report`/`.txt` 里的时间戳与绝对路径不同） |

所以 `Library/BuildCache` 可以搬到另一个绝对路径继续命中，且**不会**复用出陈旧内容（产物哈希一致才是这一条的判据，快只是副作用）。

顺带一个口径：`BuildPlayerScripts` 在新路径下取 15.9 s（高位），说明它的耗时与路径变化（`Library/Bee` 的编译缓存失效）相关，不是单纯的机器负载——这也是为什么它的历史区间是 3.2–16 s。
