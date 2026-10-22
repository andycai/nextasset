---
artifact_type: design
feature_id: nextasset-download-system
version: 3
status: approved
approved_at: 2026-10-14T13:49:01Z
frd: .mozi/work/artifacts/nextasset/2026-10-14-download-system-frd.md
frd_version: 1
depends_on:
  - nextasset-foundation
  - nextasset-manifest
  - nextasset-file-access
allowed_paths:
  - Assets/NextAsset/Runtime/Download
  - Assets/NextAsset/Tests/EditMode/Download
  - Assets/NextAsset/Tests/PlayMode/Download
verification:
  - `"/Applications/Unity/Unity.app/Contents/MacOS/Unity" -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode -testFilter NextAsset.Download -testResults "$PWD/Logs/download-editmode.xml" -logFile "$PWD/Logs/download-editmode.log"`
  - `"/Applications/Unity/Unity.app/Contents/MacOS/Unity" -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform PlayMode -testFilter NextAsset.Download.Smoke -testResults "$PWD/Logs/download-playmode.xml" -logFile "$PWD/Logs/download-playmode.log"`
---

# 设计：DownloadSystem（下载调度、更新流程与优先级准入）

## 上游引用

- FRD：`.mozi/work/artifacts/nextasset/2026-10-14-download-system-frd.md`（版本 1）
- 切片标识：`nextasset-download-system`
- 前置设计：`nextasset-foundation`、`nextasset-manifest`、`nextasset-file-access`

## 架构决策

### 决策 1：调度器只管准入，任务负责传输

调度器持有待启动任务集合，按有效优先级与车道决定放行顺序，并执行并发上限与每帧启动上限；单个任务负责一次文件传输的完整生命周期（请求、进度、校验、写盘、重试）。

- **否决：把重试与续传放进调度器**。调度器会因此持有平台与网络细节，失去可测性。

### 决策 2：文件级任务按包唯一，有效优先级取请求者最大值

同一包文件只允许存在一个任务；重复请求增加该任务的请求者计数并重算有效优先级；请求者释放后重算，归零则取消任务。

### 决策 3：续传状态只存在内存，进程结束即丢弃

任务在内存中记录已下载字节数与临时文件名；重试时携带字节区间请求头从该位置继续。应用重启后不读取任何残留临时文件，从零开始。

- **否决：持久化下载偏移**。需要处理崩溃一致性、磁盘残留与清理策略，且跨启动续传的实际收益低于其事故面。

### 决策 4：下载 VIP 槽位为硬预留，不实现在途抢占

调度器按总并发与 VIP 预留槽位划分准入额度；预留槽位仅关键优先级任务可用，空闲时不借给普通任务。高优先级到达时不影响在途传输。

### 决策 5：更新流程只提供原语，且各原语独立可观测

提供请求版本、更新清单、构造下载器三个原语；不提供串联的一键流程，也不内建强制更新或回滚策略。

### 决策 6：下载后端以接口隔离，编辑器与平台各提供实现

后端接口只包含发起请求、查询进度与取消；本机实现使用标准网络请求，编辑器模拟实现按配置速率从本地读取字节，平台实现由平台切片提供。

## 接口/数据/行为契约

### 调度契约

- 总并发与 VIP 预留槽位由下载设置提供，默认总并发 8、VIP 预留 2。
- 每帧最多启动任务数由下载设置提供，默认 4。
- 放行顺序：车道优先（关键优先级为 VIP 车道），同车道按有效优先级降序，再按加入顺序。
- 老化仅在普通车道生效：等待超过老化间隔的任务其有效优先级增加一个步长，累加上限保证达不到关键阈值。

### 任务契约

任务状态：等待、传输中、校验中、写入中、成功、失败、已取消、已暂停。任务对外提供：包名、文件名、总大小、已下载字节数、进度、错误描述。

### 重试与退避契约

失败后重试次数与退避间隔由下载设置提供，默认 3 次、间隔 1 秒、2 秒、4 秒。重试尝试期间任务保持等待状态且不释放并发名额以外的资源。重试耗尽后进入失败清单。

### 续传契约

同一次运行内的重试必须携带从已下载字节位置开始的字节区间请求头；服务端不支持区间请求时回落为整文件重下，且不得把两次内容拼接。

### 校验与写盘契约

传输完成后先校验文件大小，再校验内容哈希；两者之一不通过即判定任务失败并删除临时文件。校验通过后写入目标位置（直接覆盖写；同名文件由来源的写入实现截断，不做先删后写）。

### 统计契约

对外提供：总文件数、已完成数、失败数、总字节数、已完成字节数、当前进度、失败文件清单。统计随任务状态变化实时更新。

### 更新原语契约

- 请求远端版本号：返回版本字符串或失败结论。
- 更新清单：按指定版本请求清单字节、解密、校验、解析并落地；任一步失败返回失败且不写入清单文件。
- 构造下载器：按标签或按资源集合构造下载任务集合，不自动开始。

### 编辑器下载模拟契约

编辑器后端按配置速率读取本地文件字节序列模拟传输，支持配置速率与人为失败注入；用于无网络环境下验证更新与重试流程。

## 文件地图

| 文件 | 职责 |
| --- | --- |
| `Assets/NextAsset/Runtime/Download/DownloadSettings.cs` | 并发、预留槽位、每帧启动上限、重试与退避、老化参数 |
| `Assets/NextAsset/Runtime/Download/DownloadScheduler.cs` | 车道与槽位准入、优先级排序、老化、暂停与恢复 |
| `Assets/NextAsset/Runtime/Download/DownloadTask.cs` | 单文件传输生命周期、重试、续传、校验与写盘 |
| `Assets/NextAsset/Runtime/Download/IDownloadBackend.cs` | 下载后端接口 |
| `Assets/NextAsset/Runtime/Download/UnityWebDownloadBackend.cs` | 标准网络请求实现 |
| `Assets/NextAsset/Runtime/Download/SimulatedDownloadBackend.cs` | 编辑器模拟实现与限速、失败注入 |
| `Assets/NextAsset/Runtime/Download/DownloadStatistics.cs` | 下载统计与失败清单 |
| `Assets/NextAsset/Runtime/Download/DownloaderOperation.cs` | 业务入口操作：批量提交、进度、暂停、恢复、取消 |
| `Assets/NextAsset/Runtime/Download/RemoteService.cs` | 远端地址拼接与版本号请求 |
| `Assets/NextAsset/Runtime/Download/UpdateManifestOperation.cs` | 清单的请求、解密、校验、解析与落地 |
| `Assets/NextAsset/Tests/EditMode/Download/NextAsset.Download.Tests.asmdef` | 测试程序集定义 |
| `Assets/NextAsset/Tests/EditMode/Download/DownloadSchedulerTests.cs` | 并发上限、每帧上限、优先级放行、VIP 硬预留、老化 |
| `Assets/NextAsset/Tests/EditMode/Download/DownloadTaskTests.cs` | 重试次数、退避序列、续传偏移、哈希失败、取消 |
| `Assets/NextAsset/Tests/EditMode/Download/FakeDownloadBackend.cs` | 测试用可控后端替身 |
| `Assets/NextAsset/Tests/PlayMode/Download/NextAsset.Download.PlayMode.Tests.asmdef` | PlayMode 测试程序集定义 |
| `Assets/NextAsset/Tests/PlayMode/Download/DownloadSmokeTests.cs` | 对本地静态服务跑通版本、清单、下载与校验 |

## 执行边界

- `allowed_paths`：`Assets/NextAsset/Runtime/Download`、`Assets/NextAsset/Tests/EditMode/Download`、`Assets/NextAsset/Tests/PlayMode/Download`
- `depends_on`：`nextasset-foundation`、`nextasset-manifest`、`nextasset-file-access`
- `verification`：VS6E 运行下载的 EditMode 测试；VS6P 运行下载的 PlayMode 冒烟测试（本地静态服务）。
- 版本 2 变更：验证命令移除 `-quit`（Unity Test Framework 1.1.33 下 `-quit` 与 `-runTests` 互斥，编辑器会在测试执行前退出，导致退出码 0 但不执行任何测试、也不产出结果文件）。

## 需求与验收映射

| 需求/验收 | 契约 | 路径 | 验证 |
| --- | --- | --- | --- |
| REQ-1 | 调度契约 | `Assets/NextAsset/Runtime/Download/DownloadScheduler.cs` | VS6E |
| AC-1 | 调度契约 | `Assets/NextAsset/Runtime/Download/DownloadScheduler.cs` | VS6E |
| REQ-2 | 调度契约 | `Assets/NextAsset/Runtime/Download/DownloadScheduler.cs` | VS6E |
| AC-2 | 调度契约 | `Assets/NextAsset/Runtime/Download/DownloadScheduler.cs` | VS6E |
| REQ-3 | 调度契约 | `Assets/NextAsset/Runtime/Download/DownloadScheduler.cs` | VS6E |
| AC-3 | 调度契约 | `Assets/NextAsset/Runtime/Download/DownloadScheduler.cs` | VS6E |
| REQ-4 | 调度契约 | `Assets/NextAsset/Runtime/Download/DownloadSettings.cs` | VS6E |
| AC-4 | 调度契约 | `Assets/NextAsset/Runtime/Download/DownloadSettings.cs` | VS6E |
| AC-5 | 调度契约 | `Assets/NextAsset/Runtime/Download/DownloadScheduler.cs` | VS6E |
| REQ-5 | 调度契约 | `Assets/NextAsset/Runtime/Download/DownloadSettings.cs` | VS6E |
| AC-6 | 调度契约 | `Assets/NextAsset/Runtime/Download/DownloadScheduler.cs` | VS6E |
| AC-7 | 调度契约 | `Assets/NextAsset/Runtime/Download/DownloadScheduler.cs` | VS6E |
| REQ-6 | 任务契约与唯一性 | `Assets/NextAsset/Runtime/Download/DownloadTask.cs` | VS6E |
| AC-8 | 任务契约与唯一性 | `Assets/NextAsset/Runtime/Download/DownloadTask.cs` | VS6E |
| REQ-7 | 任务契约与唯一性 | `Assets/NextAsset/Runtime/Download/DownloadTask.cs` | VS6E |
| AC-9 | 任务契约与唯一性 | `Assets/NextAsset/Runtime/Download/DownloadTask.cs` | VS6E |
| REQ-8 | 任务契约 | `Assets/NextAsset/Runtime/Download/DownloaderOperation.cs` | VS6E |
| AC-10 | 任务契约 | `Assets/NextAsset/Runtime/Download/DownloaderOperation.cs` | VS6E |
| AC-11 | 任务契约 | `Assets/NextAsset/Runtime/Download/DownloaderOperation.cs` | VS6E |
| REQ-9 | 重试与退避契约 | `Assets/NextAsset/Runtime/Download/DownloadSettings.cs` | VS6E |
| AC-12 | 重试与退避契约 | `Assets/NextAsset/Runtime/Download/DownloadTask.cs` | VS6E |
| AC-13 | 重试与退避契约 | `Assets/NextAsset/Runtime/Download/DownloadTask.cs` | VS6E |
| REQ-10 | 续传契约 | `Assets/NextAsset/Runtime/Download/DownloadTask.cs` | VS6E |
| REQ-11 | 校验与写盘契约 | `Assets/NextAsset/Runtime/Download/DownloadTask.cs` | VS6E |
| AC-14 | 校验与写盘契约 | `Assets/NextAsset/Runtime/Download/DownloadTask.cs` | VS6E |
| REQ-12 | 统计契约 | `Assets/NextAsset/Runtime/Download/DownloadStatistics.cs` | VS6E |
| AC-15 | 统计契约 | `Assets/NextAsset/Runtime/Download/DownloadStatistics.cs` | VS6E |
| REQ-13 | 更新原语契约 | `Assets/NextAsset/Runtime/Download/RemoteService.cs` | VS6P |
| AC-16 | 更新原语契约 | `Assets/NextAsset/Runtime/Download/UpdateManifestOperation.cs` | VS6P |
| REQ-14 | 更新原语契约 | `Assets/NextAsset/Runtime/Download/UpdateManifestOperation.cs` | VS6P |
| REQ-15 | 编辑器下载模拟契约 | `Assets/NextAsset/Runtime/Download/SimulatedDownloadBackend.cs` | VS6P |
| AC-17 | 编辑器下载模拟契约 | `Assets/NextAsset/Runtime/Download/SimulatedDownloadBackend.cs` | VS6P |
| AC-18 | 续传契约 | `Assets/NextAsset/Runtime/Download/DownloadTask.cs` | VS6E |

## 回归风险

- 调度准入直接决定弱网下的可玩性；改动车道或预留槽位语义需要重跑优先级与准入断言。
- 续传偏移计算与服务端区间支持假设绑定；CDN 变更可能使续传回落为整文件重下，测试需覆盖回落路径。
- 更新原语不写入不完整清单是数据安全边界，回归时需覆盖清单校验失败后本地清单保持原样的断言。

## 版本 3 变更（2026-10-15：审查发现修复）

- **写盘语义改为直接覆盖写**：原「同名文件存在时先删后写」在写入失败时会让已被校验通过的旧包体一并消失（旧包体需重新下载）。覆盖写依赖各来源 `WriteAllBytes` 的截断语义（沙盒/平台/小游戏来源均为 `File.WriteAllBytes`，均截断）。
- **区间回落保护**：服务端起始偏移超出已收内容时直接判定任务失败，不再以零填充合成内容。此前会构造出内容错误但长度正常的字节流，仅在 `FileHash` 非空时才被哈希校验兜底（该字段允许为空）。
- **`TempPath` 残留清理保持不变**：审查曾把该机制判为死代码，经核对属于 FRD AC-18（残留临时文件不作为续传依据）的实现，且已有 EditMode/PlayMode 断言覆盖，故保留。
