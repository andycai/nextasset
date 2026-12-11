# 对标 YooAsset 3.x：能力缺失与移植候选（体检/对标模式，待确认）

- 主参照：YooAsset 3.0.7，commit `8cb910d`（2026-10-30），Apache-2.0；只做行为对照，按本仓库架构重写，不拷贝源码。
- 本仓库基线：`main@7d2fccc`。规模（实测，`find -name '*.cs' | wc -l`）：Yoo Editor 202 / Runtime 353；NextAsset Editor 44 / Runtime 81。
- 目标：列出 NextAsset 相对 YooAsset 缺失的 runtime / editor 能力（编辑器优先），给可批准的移植候选。
- 完成判据：每项有位置、证据、方案与验证命令；用户按编号批准后才动代码。
- 不可比范围：Yoo 的 Compatibility 层（2.x 兼容）、Legacy 管线、UIElements 表格框架、小游戏平台文件系统（本仓库已有 `Runtime/Platforms/`）。未跑同 workload 性能对比，I2/I4 记 `未知`。

## 已对齐（不进清单；证据：文件名 + 源码检索）

收集器窗口（多包、组、打包/寻址自定义规则 `CollectorRuleCatalog`、配置自检修复 `CollectorConfigFile.cs:181`）、Builder 窗口（SBP/内置/模拟三管线、命名样式、首包拷贝五档、包体与清单加密、增量缓存、依赖缓存库）、Reporter + `AssetBundleInspector`、即时构建菜单、按标签/按地址下载器（`DownloaderOperation.cs:174/225`）、标签、内存/磁盘清缓存、Debugger 本地文本转储。NextAsset 另有 Yoo 没有的：冗余报告、关键标签体积报告、`PackSharedAssetsAlone`、`DownloadSettings` 的并发/老化/停滞超时。

## 建议执行

- **#1 Debugger 远端真机采样**　类型: 能力缺失　严重度: P1
  - 差距：Yoo `BundleDebuggerWindow.cs:149-298` 经 `EditorConnection` 向真机发 SampleOnce、接收 `DiagnosticReport`、导出 JSON（实测）；NextAsset `DebuggerWindow.cs:192` 只读本进程 `PackageDiagnostics.Dump` 文本（实测），真机状态在编辑器里看不到。
  - 方案：Runtime 增 `DiagnosticReport` 数据快照（复用 `PackageDiagnostics` 的结构而非字符串）+ 一个回执点挂在 `NextAssetSystem` 驱动内；Editor 窗口加「连接 / 采样 / 导出 JSON」。注意 ARCHITECTURE 规定「其余模块不含条件编译分支」，`#if` 只能收进独立模块或走 `IPlatformBridge`，并补 Agent Note。
  - 验证：EditMode 用 Mock 连接断言一次往返的数据字段；PlayMode 冒烟在编辑器内 Player 采样 Space Shooter。规模：中（约 6–8 文件）。
- **#2 远端多地址回退**　类型: 能力缺失　严重度: P1
  - 差距：Yoo `IRemoteService.GetRemoteUrls(fileName)` 返回地址列表（`IRemoteService.cs:15`，实测）；NextAsset `RemoteService` 单 `BaseUrl`（`RemoteService.cs:11`，实测），CDN 故障时重试仍打同一地址（`RemoteRequestOperation.DefaultMaxRetries = 3`）。
  - 方案：`RemoteService` 接受有序地址列表，重试按 attempt 轮转；保留单地址重载。改公开构造签名 → 停下条件 2，需确认。
  - 验证：替身后端让主地址失败，断言第二次 attempt 命中备用地址；替身对 URL 参数严格（LESSONS：宽松替身造绿灯）。规模：小。
- **#3 着色器变体收集器**　类型: 能力缺失　严重度: P1（编辑器）
  - 差距：Yoo Extension 有 `ShaderVariantCollector`（窗口 + 设置 + 清单，实测目录）；NextAsset 全仓 `ShaderVariant` 零命中（实测）。变体丢失是 AssetBundle 项目最常见的真机粉/白材质来源。
  - 方案：Editor 新增「变体收集」窗口：临时场景实例化收集包内材质 → 读 `ShaderVariantCollection` → 写资产并纳入收集组。放 `Editor/Tools/`，不动构建管线。
  - 验证：`-executeMethod` 批处理对 Space Shooter 收集，断言输出 SVC 非空且覆盖其 Shader；真机材质正确性为人工核对（推断）。规模：中。
- **#4 补丁包对比器**　类型: 能力缺失　严重度: P2
  - 差距：Yoo `PackageComparatorWindow`（两版本清单比对，列出新增/变更包与体积）；NextAsset 零命中（实测）。热更前估下载量只能手算。
  - 方案：窗口读两份交付目录的清单（复用 `ManifestDeserializer`），按 `BundleEntry` 名 + CRC 比对，输出变更列表与总字节；`BuildCommand` 加 `-nextAssetCompare <旧版本>` 供 CI。
  - 验证：EditMode 用两份固定清单断言增/删/改计数与字节。规模：小。

## 可选

- **#5 同步加载**（P2，能力缺失）：Yoo 有 `LoadAssetSync/LoadSceneSync/WaitForAsyncComplete`；NextAsset 零命中（实测），首屏 UI 会不便。风险高：须在 `PriorityScheduler`、下载与 Web 来源上定义「不可同步」的明确失败，且改公开 API（停下条件 2）。验证：本地来源同步成功、Web 来源明确报错。规模：大。
- **#6 收集规则补齐**（P2）：Yoo 另有 `IGroupActiveRule`（条件启用组）与 `IAssetFilterRule`（按类型过滤），经 Activator 发现（`BundleCollectorSettingData.cs:384-488`，实测）；NextAsset 只有 `Enabled` 与 `IgnorePatterns`（实测 `CollectorConfig.cs`）。方案：沿用 `CollectorRuleCatalog` 注册加两个接口，空串走旧路径，旧资产不破格式。规模：小。
- **#7 内置资源解压/导入**（P2）：Yoo `CreateResourceUnpacker/Importer`（`ResourcePackage.cs:970-983`）；NextAsset 零命中。仅当需要「首包解到沙盒再增量覆盖」或离线导入补丁时才要，先确认产品场景。
- **#8 缓存清理筛选**（P3）：Yoo 可按标签/地址/仅未使用清盘；NextAsset `ECacheClearScope` 只有范围（实测）。方案：`ClearCacheAsync` 加可选筛选参数。
- **#9 资源查询门面**（P3）：Yoo `GetAssetInfo/IsLocationValid/GetPackageDetails`；NextAsset 已有 `Manifest.TryGetAsset`（`PackageManifest.cs:109`，实测），差一层门面与按 GUID 寻址（清单不存 GUID，需抬格式版本）。建议只做门面，GUID 不做。

## 不建议

- RawFile / Archive 管线与 RawBundle 加载：RawFile 是主动移除的（`CollectorRunner.cs:258` 注释，实测），恢复要重开那次决策。
- UIElements 表格框架、HomePage：现有 IMGUI + `VirtualListState` 已满足，迁移只是换写法。
- Macro/rsp 生成、ClearBuildCache 菜单、Builtin Catalog 生成器：内置目录走 `BuiltinFileAccess` 直读，无 catalog 需求；清缓存已在构建设置里。
- Compatibility 兼容层、Legacy 管线：本仓库无旧调用方。
- AssetReference 绘制、CollectorInspector、SpriteAtlasLoader、UIPanelMonitor：样例级，有需求再按需加。

## 顺序与确认

推荐顺序：#2（小、真实生产风险）→ #1（编辑器最大缺口）→ #3 → #4；#5 单独立项。

确认选项：`全部执行` / `执行 #1 #2 #3 #4`（推荐）/ `只做低风险`（#2 #4 #6 #8）/ `不执行`。

---

## 执行结果（确认项：全部执行，分支 `yoo-parity`，基线 `main@71f050f`）

| 项 | 状态 | 提交 | 验证 |
| --- | --- | --- | --- |
| #1 Debugger 远端真机采样 | 已做 + 真机冒烟 | `8cc06b1`、`93203ff` | EditMode 往返用例通过；播放器冒烟 `ok: true`（`platform=OSXPlayer editor=False`） |
| #2 远端多地址回退 | 已做 | `9e454c9` | `RemoteFallbackTests` 通过（第 0 次主地址、第 1 次备用地址；单地址不变） |
| #3 着色器变体收集器 | 已做 | `706800b`、`e2ebd75`、`93203ff` | 收集用例通过；生成目录不残留；冒烟 `variants=1 api=Metal` |
| #4 补丁包对比器 | 已做 | `c38af54`、`ae5458f` | 两份固定清单的增/删/改与字节断言通过；结果可导出 JSON |
| #5 同步加载 | 已做 | `ac0d89e` | 本地来源同步返回即完成、下载来源明确失败 |
| #6 收集规则（组启用 / 资源过滤） | 已做 | `faa0ca1`、`cc4a1a2` | 规则注册与旧配置兼容用例通过；构建命令退出码进日志 |
| #7 内置资源解压/导入 | **未做** | — | 需产品侧先定「哪些内置资源进首包再解出来」，无场景则无可判定判据 |
| #8 缓存清理筛选 | 已做 | `8003673` | 按标签/地址筛选删除用例通过 |
| #9 资源查询门面 | 已做（GUID 不做） | `6d8c039` | `AssetQueryTests` 4/4；销毁后一律无效 |

### 收尾提交

- `6060d47` 记录同步加载、查询门面、收集规则三处契约与四条否决（agent note）。
- `0ceda9c`、`efb0652`：URP 画质资产 schema 升到 v11；真实构建用例前后快照还原，回归不再脏工作树。
- `ab53302`：Burst AOT 设置随工具链升到版本 4。
- `93203ff`：播放器真机冒烟（`Assets/NextAsset/Tests/DiagnosticsPlayer/`，`-testFilter NextAsset.Diagnostics.Tests.PlayerSmokeTests`，`[Explicit]`）。

### 验证证据（实测）

```bash
Unity -batchmode -nographics -projectPath <worktree> -runTests -testPlatform EditMode -testResults /tmp/final.xml -logFile /tmp/final.log
# total 431 passed 424 failed 0 skipped 7

Unity -batchmode -nographics -projectPath <worktree> -runTests -testPlatform EditMode \
  -testFilter NextAsset.Diagnostics.Tests.PlayerSmokeTests -testResults /tmp/psmoke3.xml
# total 1 passed 1 failed 0
# Builds/DiagnosticsSmoke/smoke-result.json: {"ok": true, ..."variants=1 api=Metal"}

python3 Tools/ci/check_csproj_sync.py
# OK: 2827 个已登记文件覆盖 Assets/ 下全部 .cs

git status --short
# （空）
```

### 遗留缺口

- `-executeMethod ... -quit` 在本机稳定卡在 `[Package Manager] UpmClient::Connect -- Could not connect to IPC stream ... after 30.0 seconds`，冒烟因此走 `-runTests` 通道；CI 若要直连 `-executeMethod` 需另查 UPM 端口占用（`推断`）。
- 真机画面颜色/材质正确性只做到 API 级（`Shader.Find` + `isSupported` + 变体集合非空），肉眼核对仍需人工（`推断`）。
- 冒烟目前只覆盖 macOS，且按 `.app/Contents/MacOS` 解析可执行文件（`实测`）。

## 验收轮修复（审查 C 的 F1–F12 处置）

独立验收 `B` 与冷眼审查 `C` 各跑一轮后，按发现处置；C 的完整清单见本轮对话，这里只记落地与结论。

### 修掉的

| 编号 | 处置 | 提交 |
| --- | --- | --- |
| F1 内容级失败不回退 | 版本空响应 / 清单哈希不符 / 清单解析失败 / 包哈希非十六进制全部改走换地址重试 | `1595f67` |
| — 清单哈希恒等式 | **新发现**：`CRC32(payload‖crc32(payload)) ≡ 0x2144DF1C`，原比对对任何清单都通过；改为对载荷取 CRC32，构建与运行期同口径，并加回归用例 | `1595f67` |
| F2 注销匹配不到 | `PlayerConnection` 注册拿到的 `UnityAction` 存进字典，注销复用同一实例 | `6d89931` |
| F5 损坏清单当裸清单 | 先按「首字段等于当前格式版本」加守卫；审查证明该判定恒为真，改为**彻底删除未校验读取降级**，`TryLoadManifest` 只保留完整性校验一条路径（`23c2cd4`） | `889c699` → `23c2cd4` |
| F8 注释被抢走 | 说明归位到 `InUseFileNames()` | `2661180` |

### 记录未改的

- **F3** 清缓存的筛选删除与并发下载无互斥（Windows 删除失败 / Linux 读到写入中的文件）：跨平台行为差异大，改动需要设计层决策。
- **F4** 按标签清缓存读 bundle 级标签、资源级标签在 `CollectResult.TagsByPath`，用户可能清到 0 个文件：需产品先定义“按标签清缓存”的语义。
- **F6** 续传与换地址叠加：主备字节不一致时必然 CRC 失败，失败后走全量重下（正确的兜底），只损失带宽。
- **F7** `UnityAssetEngine` 同步实现零断言：真机 IO 行为需要设备侧取证，替身测试无法覆盖。
- **F9** 冒烟产物放在 `Resources/`（`Resources.Load` 需要）+ gitignore：会进产品包，需产品决定是否接受。
- **F10/F11** `RemoteService(null, …)` 编译歧义、提交编号与报告编号不对应：低风险，未动。
- **F12** 文档删了两条教训：分支从未改过 `LESSONS.md`，rebase 后自然消失。

### 第二轮证据（实测）

```bash
Unity -batchmode -nographics -projectPath <worktree> -runTests -testPlatform EditMode -testResults /tmp/full2.xml
# total 436 passed 429 failed 0 skipped 7；grep -c "error CS" = 0
```

修复过程中自身踩到的两个坑，已固化进用例而不是只写在文档里：`Drive` 用真实时钟，退避没走完就到不了终态（用例改传 `backoffSeconds: new[]{0.0}`）；哈希用例原先用整份文件 CRC 当期望值，正是恒等式让它“通过”。

## 第三轮处置（审查 C 于 `2245aad..6369ef7`）

第三轮独立验收 `B`（worktree `.worktrees/verify-6369ef7`）结论 PASS；审查 `C` 结论 OK with notes，留下两处 P2 与五处 P3，本轮全部处置。

| 编号 | 问题 | 处置 | 提交 |
| --- | --- | --- | --- |
| P2-1 | `USAGE.md` 两处仍写「落盘清单二进制的 CRC32」 | 统一为「清单载荷（不含尾部 CRC32）的 CRC32」 | `d35173e` |
| P2-2 | 手册缺 `NextAsset/补丁包对比` 与 `-nextAssetCompare` | 菜单表、CLI 参数表各补一行 | `d35173e` |
| P3-1 | 非完整性错误也被套「完整性校验: 」前缀 | 去掉该前缀，保留反序列化器原文（完整性失败本身自带前缀） | `5425299` |
| P3-2 | 加密清单失败无下一步 | 提示追加「关闭 `ManifestEncryptorName` 后用明文包根对比」 | `5425299` |
| P3-3 | `CollectorTests` 期望值自指 | 测试内独立算 `CRC32.Compute(manifestBytes[0..^4])` | `5425299` |
| P3-4 | `Encryption.cs` 注释与实际相反 | 改为「按加密前明文载荷计算」 | `5425299` |
| P3-5 | 缺少对比器决策记录 | 新增 `docs/mozi/agent-notes/implemented/bug-fix/2026-12-11-comparator-requires-verifiable-manifest.md` | `5e45d61` |

### 第三轮证据（实测）

```bash
/Applications/Unity/Unity.app/Contents/MacOS/Unity -batchmode -nographics \
  -projectPath <worktree> -runTests -testPlatform EditMode -testResults /tmp/ny-full3.xml
# total 435 passed 428 failed 0 skipped 7；grep -c "error CS" = 0
```

### 第三轮复验的补充结论（实测）

- `NextAsset.PackageComparator.Tests` **不是**可用的过滤名：asmdef 名与命名空间不一致，真实命名空间是 `NextAsset.Editor.Tools.Tests`；按 asmdef 名过滤会 0 命中并“通过”。
- 「载荷篡改 + 尾部 CRC 重算对齐」会被接受是 CRC32 的固有性质，不是本次回归；抗恶意替换依赖 `.hash`，而它同样是 CRC32、不是签名。
