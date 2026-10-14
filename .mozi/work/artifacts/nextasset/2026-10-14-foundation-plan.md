---
artifact_type: plan
feature_id: nextasset-foundation
version: 1
status: derived
design: .mozi/work/artifacts/nextasset/2026-10-14-foundation-design.md
design_version: 1
---

# 计划：Foundation（异步操作框架与基础工具）

## 任务单元序列

### T-01 建立运行时程序集与命名空间骨架

- 目标：创建运行时程序集定义与空目录结构，使后续文件有归属且命名空间根固定。
- 前置依赖：无。
- 范围：`Assets/NextAsset/Runtime/NextAsset.Runtime.asmdef`。
- 做法：新建 `Assets/NextAsset/Runtime/NextAsset.Runtime.asmdef`，字段取 name=NextAsset.Runtime、rootNamespace=NextAsset、autoReferenced=true、无外部引用；随后创建 `AsyncOperation` 与 `Utility` 两个子目录。
- 完成定义 DoD：Unity batchmode 编译工程返回退出码 0；磁盘上存在该 asmdef 与两个子目录。
- 验证：VS1 的 EditMode 运行前置编译通过。

### T-02 实现二进制写入工具

- 目标：提供定长整数、长度前缀字符串与长度前缀数组的写入能力。
- 前置依赖：T-01。
- 范围：`Assets/NextAsset/Runtime/Utility/BufferWriter.cs`。
- 做法：实现可增长字节缓冲；写入接口接受 8/16/32/64 位整数、字符串、字节数组与整数数组；统一使用小端序；提供取得字节序列与重置方法。
- 完成定义 DoD：写入一组混合值后取出的字节长度等于按格式计算的期望长度（AC-14）。
- 验证：VS1，由 UtilityTests 断言长度。

### T-03 实现二进制读取工具

- 目标：按写入格式读回全部值，越界时给出失败结论。
- 前置依赖：T-02。
- 范围：`Assets/NextAsset/Runtime/Utility/BufferReader.cs`。
- 做法：持有只读字节序列与游标；按序读取对应类型；每次读取前校验剩余长度，不足时返回失败并置错误描述；提供剩余长度与游标位置。
- 完成定义 DoD：对 T-02 写出的字节序列逐项读回与写入值相等（AC-14）；对截断序列读取返回失败。
- 验证：VS1，由 UtilityTests 断言往返与失败路径。

### T-04 实现 CRC32 校验工具

- 目标：对任意字节序列产生标准 CRC32 校验值。
- 前置依赖：T-01。
- 范围：`Assets/NextAsset/Runtime/Utility/CRC32.cs`。
- 做法：使用标准多项式与 256 项查表；提供单次计算与增量更新两种入口；空序列返回标准初值。
- 完成定义 DoD：空序列、单字节序列与长序列的计算结果与标准参考值一致（AC-15）。
- 验证：VS1，由 UtilityTests 断言三组参考值。

### T-05 实现路径工具与分级日志

- 目标：统一路径分隔符并折叠相对片段；提供四级日志与最低级别过滤。
- 前置依赖：T-01。
- 范围：`Assets/NextAsset/Runtime/Utility/PathUtility.cs`、`Assets/NextAsset/Runtime/Utility/NextLogger.cs`。
- 做法：路径工具把反斜杠转为正斜杠并折叠 `.` 与 `..` 片段，不改变大小写；日志工具定义 Debug/Info/Warning/Error 四级，按设置的最低级别过滤，输出带模块名前缀。
- 完成定义 DoD：混用分隔符的两个等价路径规整后字符串相等；低于最低级别的日志不产生输出。
- 验证：VS1，由 UtilityTests 断言。

### T-06 实现运行时设置值对象

- 目标：集中承载总槽位、VIP 预留槽位、老化间隔、老化上限与日志级别，并提供默认值。
- 前置依赖：T-05。
- 范围：`Assets/NextAsset/Runtime/Utility/NextAssetSettings.cs`。
- 做法：以不可变值对象实现，字段含总槽位默认 8、VIP 预留默认 2、磁盘加载预留默认 1、老化间隔默认 5 秒、老化上限保证达不到关键阈值 1000、日志级别默认 Warning；提供全量构造与默认构造。
- 完成定义 DoD：默认构造实例的各字段等于上述默认值；构造时传入越界值（如预留大于总数）返回失败或抛出可预期异常并在测试中固定。
- 验证：VS1，由 UtilityTests 与 PrioritySchedulingTests 断言默认值。

### T-07 定义操作状态与操作基类的状态机

- 目标：让操作具备未开始、进行中、成功、失败四态与进度、错误描述、完成标志。
- 前置依赖：T-06。
- 范围：`Assets/NextAsset/Runtime/AsyncOperation/EOperationStatus.cs`、`Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationBase.cs`。
- 做法：定义状态枚举；基类提供受保护的开始、置成功、置失败三个入口，公开只读的状态、进度、错误、是否完成；完成后状态不可再次变更，重复置成功或置失败被忽略。
- 完成定义 DoD：新建操作处于未开始且进度为 0；置成功后状态为成功、错误为空；再次置失败不改变已有成功状态。
- 验证：VS1，由 AsyncOperationTests 断言。

### T-08 实现完成通知与三种等待方式

- 目标：让同一操作可被 await、协程 yield 与同步等待消费，且断言语义一致。
- 前置依赖：T-07。
- 范围：`Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationBase.cs`、`Assets/NextAsset/Runtime/AsyncOperation/OperationAwaiter.cs`。
- 做法：基类持订阅列表，进入完成态时按序同步调用；实现等待器结构体返回是否已完成并在未完成时把续体挂到订阅列表；实现枚举器接口使 MoveNext 返回是否未完成；实现同步等待方法，循环推进该操作直至完成且不受帧内切片限制；同步等待失败操作时返回失败而不抛异常。
- 完成定义 DoD：三种方式对同一操作得到相同状态与结果（AC-10）；同一订阅者只收到一次通知且对已完成操作再次订阅立即收到一次通知（AC-12）；同步等待失败操作不抛未捕获异常（AC-11）。
- 验证：VS1，由 AsyncOperationTests 断言四组行为。

### T-09 实现子操作组合

- 目标：父操作在其全部子操作完成前不进入完成态，子操作失败时父操作失败。
- 前置依赖：T-08。
- 范围：`Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationBase.cs`。
- 做法：基类提供添加子操作入口，维护子操作列表；父操作推进时逐个推进子操作；任一子操作失败即置父操作失败并携带该子操作错误；全部成功后才允许置成功。
- 完成定义 DoD：父操作在子操作未全部完成时状态仍为进行中；子操作失败时父操作为失败且错误非空。
- 验证：VS1，由 AsyncOperationTests 断言。

### T-10 实现优先级排序与车道槽位准入

- 目标：待执行操作按车道与有效优先级排序，并受总槽位与预留槽位约束。
- 前置依赖：T-09。
- 范围：`Assets/NextAsset/Runtime/AsyncOperation/PriorityScheduler.cs`。
- 做法：维护待执行表与执行表；排序键为车道、车道内有效优先级、提交序号三元组；车道由基础优先级是否达到关键阈值决定；每帧按排序键取项准入，VIP 项占用预留槽位，普通项受总槽位减预留槽位约束；预留槽空闲时不借给普通项。
- 完成定义 DoD：优先级 -100、0、1000 的三项按降序开始；同优先级按提交顺序开始；总槽位 8 与预留 2 下并发普通项不超过 6；预留槽空出时关键项立即准入。
- 验证：VS1，由 PrioritySchedulingTests 断言 AC-1、AC-2、AC-5、AC-6。

### T-11 实现老化提升并锁定车道边界

- 目标：普通车道内等待越久有效优先级越高，且提升后不得进入 VIP 车道。
- 前置依赖：T-10。
- 范围：`Assets/NextAsset/Runtime/AsyncOperation/PriorityScheduler.cs`。
- 做法：按真实时间累加等待时长；每满一个老化间隔给该普通项的有效优先级增加一个步长；总增量受上限约束，上限保证有效优先级严格小于关键阈值；老化只作用于普通车道项。
- 完成定义 DoD：普通项排队超过一个老化间隔后其排序位置优先于此后加入的同类项；无论累加多久，其排序位置始终在任何关键优先级项之后。
- 验证：VS1，由 PrioritySchedulingTests 断言 AC-3、AC-4。

### T-12 实现共享工作登记与优先级传播

- 目标：共享工作取请求者优先级最大值，并在请求者变化时重排队，支持依赖继承。
- 前置依赖：T-11。
- 范围：`Assets/NextAsset/Runtime/AsyncOperation/SharedWorkRegistry.cs`、`Assets/NextAsset/Runtime/AsyncOperation/PriorityScheduler.cs`。
- 做法：登记表以工作标识为键维护请求者集合与依赖方集合；有效优先级取工作自身请求者与全部依赖方的最大值；请求者注册、释放、改优先级、依赖建立四个时机触发重算并通知调度器重排；请求者归零时移除登记。
- 完成定义 DoD：两个不同优先级请求者共享同一工作时有效优先级等于较大者；高优先级请求者释放后回落到剩余最大值；依赖方为关键优先级时被依赖项有效优先级不低于它。
- 验证：VS1，由 PrioritySchedulingTests 断言 AC-7、AC-8、AC-9。

### T-13 实现操作系统与自动驱动

- 目标：操作无需业务手动驱动即可推进，同时保留手动驱动入口，且两者互斥。
- 前置依赖：T-12。
- 范围：`Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationSystem.cs`。
- 做法：提供全局操作注册与每帧推进入口；在运行时初始化阶段注册钩子并按需创建隐藏常驻对象用于自动驱动；若业务先调用手动驱动入口则不再创建自动对象；提供按操作查询待执行数量与执行中数量的只读入口供测试观测。
- 完成定义 DoD：不手动调用任何驱动入口时提交的操作能自行完成；调用手动驱动入口后自动对象不被创建；两种方式下操作均完成。
- 验证：VS1，由 AsyncOperationTests 断言 AC-13。

### T-14 补齐基础工具与调度测试程序集

- 目标：建立测试程序集并把 T-02 至 T-13 的断言落成可运行测试。
- 前置依赖：T-13。
- 范围：`Assets/NextAsset/Tests/EditMode/Foundation`。
- 做法：新建 `Assets/NextAsset/Tests/EditMode/Foundation/NextAsset.Foundation.Tests.asmdef` 引用运行时程序集与测试框架；实现 `AsyncOperationTests.cs`、`PrioritySchedulingTests.cs`、`UtilityTests.cs`，覆盖 AC-1 至 AC-16 全部条目；测试中使用可注入的推进入口而非等待真实帧。
- 完成定义 DoD：VS1 运行结果为全部测试通过且失败数为 0；AC-1 至 AC-16 每条至少有断言覆盖。
- 验证：VS1 与 VS2。

### T-15 固定行数基线

- 目标：记录运行时行数基线，供后续切片对照预算。
- 前置依赖：T-14。
- 范围：`Assets/NextAsset/Runtime/AsyncOperation`、`Assets/NextAsset/Runtime/Utility`。
- 做法：运行行数统计命令，把结果写入构建日志或本地记录；与设计中操作框架 500 行、基础工具 450 行的预算对照，超出时在计划执行记录中说明原因。
- 完成定义 DoD：VS2 输出的行数可读取且已记录；本切片范围内无未归属文件。
- 验证：VS2。