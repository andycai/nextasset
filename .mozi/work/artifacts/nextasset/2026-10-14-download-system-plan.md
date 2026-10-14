---
artifact_type: plan
feature_id: nextasset-download-system
version: 1
status: derived
design: .mozi/work/artifacts/nextasset/2026-10-14-download-system-design.md
design_version: 1
---

# 计划：DownloadSystem（下载调度、更新流程与优先级准入）

## 任务单元序列

### T-01 定义下载设置与后端接口

- 目标：集中承载并发、预留槽位、每帧上限、重试退避与老化参数，并隔离传输实现。
- 前置依赖：foundation 计划 T-06、manifest 计划 T-01、file-access 计划 T-01。
- 范围：`Assets/NextAsset/Runtime/Download/DownloadSettings.cs`、`Assets/NextAsset/Runtime/Download/IDownloadBackend.cs`。
- 做法：设置字段含总并发默认 8、VIP 预留默认 2、每帧启动上限默认 4、重试默认 3 次、退避默认 1/2/4 秒、老化间隔默认 5 秒；后端接口含发起请求、查询进度与已下载字节、取消请求。
- 完成定义 DoD：默认构造实例各字段等于上述默认值；后端接口可被一个测试替身实现且工程编译通过。
- 验证：VS6E 编译通过并由 DownloadSchedulerTests 断言默认值。

### T-02 实现测试用可控后端替身

- 目标：让调度与任务逻辑可在无网络环境下确定性地测试。
- 前置依赖：T-01。
- 范围：`Assets/NextAsset/Tests/EditMode/Download/FakeDownloadBackend.cs`。
- 做法：替身按测试指定速率产出字节，支持指定总大小、指定在传输若干字节后失败、支持按请求头返回指定区间的字节；记录每次请求的区间起点供断言。
- 完成定义 DoD：替身可被配置为成功、指定位置失败与区间请求三种模式，且记录的区间起点可读。
- 验证：VS6E，由 DownloadTaskTests 使用。

### T-03 实现调度器并发与每帧准入

- 目标：限制同时传输数量与单帧启动数量。
- 前置依赖：T-02。
- 范围：`Assets/NextAsset/Runtime/Download/DownloadScheduler.cs`。
- 做法：维护待启动任务集合与传输中集合；每帧最多启动设置中的每帧上限数量；传输中数量不超过总并发；任务完成或失败后释放名额。
- 完成定义 DoD：提交远多于并发上限的任务时传输中数量不超过上限；单帧新启动数量不超过每帧上限。
- 验证：VS6E，由 DownloadSchedulerTests 断言 AC-1、AC-2。

### T-04 实现优先级放行与 VIP 硬预留

- 目标：按车道与有效优先级放行，预留槽位仅关键优先级可用。
- 前置依赖：T-03。
- 范围：`Assets/NextAsset/Runtime/Download/DownloadScheduler.cs`、`Assets/NextAsset/Runtime/Download/DownloadSettings.cs`。
- 做法：放行顺序为先车道后有效优先级再加入顺序；车道以基础优先级是否达到关键阈值判定；普通任务同时启动数不超过总并发减预留；预留槽空闲时不借给普通任务。
- 完成定义 DoD：总并发 8 与预留 2 下并发普通任务不超过 6；已有 6 个普通任务传输时关键任务立即启动；普通任务不占用预留槽。
- 验证：VS6E，由 DownloadSchedulerTests 断言 AC-4、AC-5、AC-7。

### T-05 实现老化提升与车道边界锁定

- 目标：普通任务等待越久有效优先级越高，且不得越入 VIP 车道。
- 前置依赖：T-04。
- 范围：`Assets/NextAsset/Runtime/Download/DownloadScheduler.cs`。
- 做法：按真实时间累加等待时长，每满一个老化间隔增加一个步长，总增量受上限约束，上限保证有效优先级严格小于关键阈值；老化只作用于普通车道任务。
- 完成定义 DoD：排队超过一个老化间隔的普通任务先于此后加入的同类任务启动；无论等待多久其排序位置始终在所有关键任务之后。
- 验证：VS6E，由 DownloadSchedulerTests 断言 AC-3、AC-6。

### T-06 实现任务唯一性与请求者优先级传播

- 目标：同一包文件只有一个任务，有效优先级取请求者最大值。
- 前置依赖：T-05。
- 范围：`Assets/NextAsset/Runtime/Download/DownloadTask.cs`。
- 做法：任务以包标识为唯一键；重复请求增加请求者计数并重算有效优先级为全部请求者的最大值；请求者释放后重算，归零则取消任务并清理产物；有效优先级变化时通知调度器重排。
- 完成定义 DoD：两个请求者请求同一文件只产生一个任务；一方以更高优先级请求后任务有效优先级升高；高优先级请求者释放后回落到剩余最大值。
- 验证：VS6E，由 DownloadTaskTests 断言 AC-8、AC-9。

### T-07 实现传输生命周期、重试与续传

- 目标：完成一次传输的完整流程，失败按退避重试并从已下载位置继续。
- 前置依赖：T-06。
- 范围：`Assets/NextAsset/Runtime/Download/DownloadTask.cs`。
- 做法：任务持有已下载字节数与内存临时文件名；失败后按设置次数与退避间隔重试；同一次运行内的重试携带从已下载字节位置开始的区间请求头；服务端不支持区间时回落整文件重下且丢弃原有临时内容；重试耗尽后进入失败清单。
- 完成定义 DoD：重试请求携带的区间起点等于中断时已下载字节数；重试次数达到上限后任务失败且不再重试；不支持区间时结果内容不出现拼接。
- 验证：VS6E，由 DownloadTaskTests 断言 AC-12、AC-13、AC-18。

### T-08 实现校验、写盘与暂停恢复取消

- 目标：传输完成后校验并写盘，任务可暂停、恢复与取消。
- 前置依赖：T-07。
- 范围：`Assets/NextAsset/Runtime/Download/DownloadTask.cs`。
- 做法：传输完成先比对文件大小再比对内容哈希，任一不符即失败并删除临时文件；通过后写入目标位置，同名文件先删后写；暂停停止继续传输、恢复继续、取消终止传输并清理未完成产物。
- 完成定义 DoD：内容与清单哈希不符时任务失败且不标记为已完成；暂停后不再传输、恢复后完成；取消后不残留影响后续下载的文件。
- 验证：VS6E，由 DownloadTaskTests 断言 AC-10、AC-11、AC-14。

### T-09 实现统计与进度汇总

- 目标：对外提供总量、已完成量、失败清单与当前进度。
- 前置依赖：T-08。
- 范围：`Assets/NextAsset/Runtime/Download/DownloadStatistics.cs`、`Assets/NextAsset/Runtime/Download/DownloaderOperation.cs`。
- 做法：统计随任务状态变化实时更新文件总数、已完成数、失败数、总字节数、已完成字节数；下载器操作聚合多个任务并对外暴露进度、暂停、恢复与取消；包含按标签与按资源集合构造任务集的入口。
- 完成定义 DoD：传输过程中进度数值单调不减；失败任务出现在失败清单中且不计入已完成数。
- 验证：VS6E，由 DownloadTaskTests 断言 AC-15。

### T-10 实现远端服务与更新原语

- 目标：提供请求版本、更新清单、构造下载器三个独立原语。
- 前置依赖：T-09。
- 范围：`Assets/NextAsset/Runtime/Download/RemoteService.cs`、`Assets/NextAsset/Runtime/Download/UpdateManifestOperation.cs`。
- 做法：远端服务按基础地址与包名拼接版本、清单、包体三类地址并请求版本字符串；更新清单按指定版本请求清单字节、解密、校验、解析并落地，任一步失败返回失败且不写入清单文件；构造下载器只生成任务集合不自动开始。
- 完成定义 DoD：三个原语可分别调用与观测；清单校验失败时本地清单文件保持原样；构造下载器后未调用开始则无任务处于传输中。
- 验证：VS6P，由 DownloadSmokeTests 断言 AC-16。

### T-11 实现编辑器下载模拟后端

- 目标：在无网络环境下按配置速率模拟传输并支持失败注入。
- 前置依赖：T-10。
- 范围：`Assets/NextAsset/Runtime/Download/SimulatedDownloadBackend.cs`。
- 做法：按设置速率从本地字节序列产出数据，支持指定速率与在指定字节位置注入失败；与真实后端实现同一接口。
- 完成定义 DoD：限定速率下实际传输速率受约束且下载可完成；注入失败后任务按重试规则处理。
- 验证：VS6P，由 DownloadSmokeTests 断言 AC-17。

### T-12 建立下载测试程序集并覆盖全部验收条件

- 目标：把 AC-1 至 AC-18 落成可运行测试。
- 前置依赖：T-11。
- 范围：`Assets/NextAsset/Tests/EditMode/Download`、`Assets/NextAsset/Tests/PlayMode/Download`。
- 做法：新建 `Assets/NextAsset/Tests/EditMode/Download/NextAsset.Download.Tests.asmdef` 与 `Assets/NextAsset/Tests/PlayMode/Download/NextAsset.Download.PlayMode.Tests.asmdef`；实现 `DownloadSchedulerTests.cs`、`DownloadTaskTests.cs`、`DownloadSmokeTests.cs`；PlayMode 测试在测试夹具内启动一个本地静态文件服务并在结束时停止。
- 完成定义 DoD：VS6E 与 VS6P 运行结果为全部测试通过且失败数为 0；AC-1 至 AC-18 每条至少有一个断言；测试结束后本地服务进程已停止。
- 验证：VS6E 与 VS6P。