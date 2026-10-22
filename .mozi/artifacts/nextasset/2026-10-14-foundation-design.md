---
artifact_type: design
feature_id: nextasset-foundation
version: 3
status: approved
approved_at: 2026-10-14T13:49:01Z
frd: .mozi/work/artifacts/nextasset/2026-10-14-foundation-frd.md
frd_version: 1
depends_on: []
allowed_paths:
  - Assets/NextAsset/Runtime/AsyncOperation
  - Assets/NextAsset/Runtime/Utility
  - Assets/NextAsset/Runtime/NextAsset.Runtime.asmdef
  - Assets/NextAsset/Tests/EditMode/Foundation
verification:
  - `"/Applications/Unity/Unity.app/Contents/MacOS/Unity" -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode -testFilter NextAsset.Foundation -testResults "$PWD/Logs/foundation-editmode.xml" -logFile "$PWD/Logs/foundation-editmode.log"`
  - `find Assets/NextAsset/Runtime -name "*.cs" -exec cat {} + | wc -l`
---

# 设计：Foundation（异步操作框架与基础工具）

## 上游引用

- FRD：`.mozi/work/artifacts/nextasset/2026-10-14-foundation-frd.md`（版本 1）
- 切片标识：`nextasset-foundation`
- 前置设计：无

## 架构决策

### 决策 1：自定义操作对象，而非回调或协程封装

采用单一基类承载状态、进度、错误、优先级、子操作与完成通知，业务通过三种等待方式消费同一对象。

- **否决：纯回调**。多个异步步骤串联时形成嵌套，且无法在初始化路径上同步等待。
- **否决：仅协程**。协程无法在两个操作之间做条件组合，也无法表达同步等待。
- **否决：直接依赖第三方异步库**。核心零依赖是硬约束。

### 决策 2：优先级是调度键，不是字段

调度器维护一张按排序键排序的待执行表，排序键由三元组构成：车道、车道内有效优先级、提交序号。有效优先级由基础优先级、等待时长老化量与共享请求者最大值三层计算得出。任何影响排序键的事件（提交、优先级变更、请求者释放、依赖建立、老化节拍）都触发重算。

- **否决：只在提交时排一次序**。请求者释放后优先级下降无法反映，高优先级会永久霸占。
- **否决：把老化做成独立补丁**。老化必须与车道判定在同一排序键内完成，否则普通项会漂移进 VIP 车道。

### 决策 3：车道与槽位准入分离

车道决定排序分组，槽位决定准入。VIP 车道持有专属槽位计数，普通车道的执行中数量受总槽位减预留槽位约束。预留槽空闲时也**不**借给普通请求。

- **否决：可借用预留**。借用版本与纯优先级在延迟上等价，只增加借用与归还逻辑。

### 决策 4：三种等待方式共用一条完成通知通道

操作完成时按订阅顺序调用通知列表；语言级等待器、协程等待与同步等待全部注册为普通订阅者。已完成的操作再次订阅时立即通知。同步等待通过在主循环外反复推进该操作实现。

### 决策 5：自动驱动与手动驱动并存且互斥

自动驱动在运行时初始化阶段注册，创建隐藏的常驻对象；手动驱动入口若被业务调用，则不再创建自动对象。

## 接口/数据/行为契约

### 操作状态与生命周期

状态取值：未开始、进行中、成功、失败。进入成功或失败后即为完成，完成状态不可逆。进度为 0 到 1 的浮点值，未开始时为 0。错误描述在成功时为空。

### 优先级契约

- 类型为 32 位有符号整数，允许负值，数值越大越优先。
- 约定常量：后台 -100、常规 0 到 100、关键 1000。
- VIP 车道判定：基础优先级大于等于关键阈值。
- 有效优先级 = 基础优先级 + 老化量，老化量仅对普通车道累加且有上限，上限保证其不得达到关键阈值。

### 调度与准入契约

- 待执行项按排序键升序取出，排序键第一维为车道（VIP 小于普通，表示 VIP 优先）。
- 总槽位与 VIP 预留槽位由运行时设置提供，默认总槽位 8、VIP 预留 2、磁盘加载预留 1。
- 普通车道执行中数量上限 = 总槽位 - 预留槽位。
- VIP 项在预留槽有空位时立即准入，不等待普通项结束。

### 优先级传播契约

- 共享工作的有效优先级 = 全部活动请求者基础优先级的最大值。
- 请求者注册、释放、改优先级三个时机触发重算；重算导致排序键变化时需重新排序。
- 依赖关系通过显式的被依赖项注册建立；被依赖项的有效优先级取自身请求者与所有依赖方的最大值。

### 完成通知契约

完成通知在操作进入完成状态时同步触发。通知过程中新增的订阅者若在通知结束后操作已完成，立即收到通知。同一订阅者引用被注册两次时视为两次订阅，各自收到一次通知；框架内部只注册一次。

### 同步等待契约

同步等待会推进目标操作直至完成，且在推进期间不受帧内时间切片限制。同步等待一个失败操作返回失败结论，不抛出未捕获异常。

### 工具契约

- 二进制写入与读取支持定长整数、长度前缀字符串、长度前缀数组；读写使用同一字节序约定。
- CRC32 使用标准多项式与查表实现，对同一字节序列产生稳定结果，空序列返回标准初值。
- 日志分四级，可在设置中调整最低级别；未配置时使用默认级别。
- 路径工具统一分隔符并折叠相对片段，不做大小写转换。

### 运行时设置契约

设置以不可变值对象提供，包含总槽位、VIP 预留槽位、老化间隔、老化上限、日志级别。默认值在类型内硬编码，允许后续切片以代码方式覆盖。

## 文件地图

| 文件 | 职责 |
| --- | --- |
| `Assets/NextAsset/Runtime/NextAsset.Runtime.asmdef` | 运行时程序集定义，命名空间根为 NextAsset |
| `Assets/NextAsset/Runtime/AsyncOperation/EOperationStatus.cs` | 操作状态枚举 |
| `Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationBase.cs` | 操作基类：状态、进度、错误、优先级、子操作、完成通知、三种等待方式 |
| `Assets/NextAsset/Runtime/AsyncOperation/OperationAwaiter.cs` | 语言级等待器结构体，把完成通知桥接为续体调用 |
| `Assets/NextAsset/Runtime/AsyncOperation/PriorityScheduler.cs` | 排序键计算、车道与槽位准入、老化节拍、优先级传播重算 |
| `Assets/NextAsset/Runtime/AsyncOperation/SharedWorkRegistry.cs` | 共享工作登记表：请求者集合、最大值计算、依赖继承 |
| `Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationSystem.cs` | 全局操作注册、自动驱动注册与手动驱动入口、每帧推进 |
| `Assets/NextAsset/Runtime/Utility/BufferWriter.cs` | 二进制写入工具 |
| `Assets/NextAsset/Runtime/Utility/BufferReader.cs` | 二进制读取工具 |
| `Assets/NextAsset/Runtime/Utility/CRC32.cs` | CRC32 查表实现 |
| `Assets/NextAsset/Runtime/Utility/PathUtility.cs` | 路径分隔符统一与片段折叠 |
| `Assets/NextAsset/Runtime/Utility/NextLogger.cs` | 分级日志 |
| `Assets/NextAsset/Runtime/Utility/NextAssetSettings.cs` | 运行时设置值对象与默认值 |
| `Assets/NextAsset/Tests/EditMode/Foundation/NextAsset.Foundation.Tests.asmdef` | 测试程序集定义 |
| `Assets/NextAsset/Tests/EditMode/Foundation/AsyncOperationTests.cs` | 状态、子操作、完成通知、三种等待方式与同步等待失败路径 |
| `Assets/NextAsset/Tests/EditMode/Foundation/PrioritySchedulingTests.cs` | 排序、车道、预留槽位、老化、共享最大值、依赖继承 |
| `Assets/NextAsset/Tests/EditMode/Foundation/UtilityTests.cs` | 二进制往返、CRC32 参考值、路径规整 |

## 执行边界

- `allowed_paths`：`Assets/NextAsset/Runtime/AsyncOperation`、`Assets/NextAsset/Runtime/Utility`、`Assets/NextAsset/Runtime/NextAsset.Runtime.asmdef`、`Assets/NextAsset/Tests/EditMode/Foundation`
- `depends_on`：无
- `verification`：V1 运行 Foundation 的 EditMode 测试；V2 统计运行时代码行数。
- 版本 2 变更：验证命令移除 `-quit`（Unity Test Framework 1.1.33 下 `-quit` 与 `-runTests` 互斥，编辑器会在测试执行前退出，导致退出码 0 但不执行任何测试、也不产出结果文件）。

## 需求与验收映射

| 需求/验收 | 契约 | 路径 | 验证 |
| --- | --- | --- | --- |
| REQ-1 | 操作状态与生命周期 | `Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationBase.cs` | V1 |
| AC-16 | 子操作组合 | `Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationBase.cs` | V1 |
| REQ-2 | 三种等待方式 | `Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationBase.cs` | V1 |
| AC-10 | 三种等待方式 | `Assets/NextAsset/Runtime/AsyncOperation/OperationAwaiter.cs` | V1 |
| AC-11 | 同步等待契约 | `Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationBase.cs` | V1 |
| REQ-3 | 子操作组合 | `Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationBase.cs` | V1 |
| REQ-4 | 完成通知契约 | `Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationBase.cs` | V1 |
| AC-12 | 完成通知契约 | `Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationBase.cs` | V1 |
| REQ-5 | 自动驱动与手动驱动 | `Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationSystem.cs` | V1 |
| AC-13 | 自动驱动与手动驱动 | `Assets/NextAsset/Runtime/AsyncOperation/AsyncOperationSystem.cs` | V1 |
| REQ-6 | 调度与准入契约 | `Assets/NextAsset/Runtime/AsyncOperation/PriorityScheduler.cs` | V1 |
| AC-1 | 调度与准入契约 | `Assets/NextAsset/Runtime/AsyncOperation/PriorityScheduler.cs` | V1 |
| AC-2 | 调度与准入契约 | `Assets/NextAsset/Runtime/AsyncOperation/PriorityScheduler.cs` | V1 |
| REQ-7 | 调度与准入契约 | `Assets/NextAsset/Runtime/AsyncOperation/PriorityScheduler.cs` | V1 |
| AC-5 | 调度与准入契约 | `Assets/NextAsset/Runtime/AsyncOperation/PriorityScheduler.cs` | V1 |
| AC-6 | 调度与准入契约 | `Assets/NextAsset/Runtime/AsyncOperation/PriorityScheduler.cs` | V1 |
| REQ-8 | 优先级契约 | `Assets/NextAsset/Runtime/AsyncOperation/PriorityScheduler.cs` | V1 |
| AC-3 | 优先级契约 | `Assets/NextAsset/Runtime/AsyncOperation/PriorityScheduler.cs` | V1 |
| AC-4 | 优先级契约 | `Assets/NextAsset/Runtime/AsyncOperation/PriorityScheduler.cs` | V1 |
| REQ-9 | 优先级传播契约 | `Assets/NextAsset/Runtime/AsyncOperation/SharedWorkRegistry.cs` | V1 |
| AC-7 | 优先级传播契约 | `Assets/NextAsset/Runtime/AsyncOperation/SharedWorkRegistry.cs` | V1 |
| AC-8 | 优先级传播契约 | `Assets/NextAsset/Runtime/AsyncOperation/SharedWorkRegistry.cs` | V1 |
| REQ-10 | 优先级传播契约 | `Assets/NextAsset/Runtime/AsyncOperation/SharedWorkRegistry.cs` | V1 |
| REQ-11 | 优先级传播契约 | `Assets/NextAsset/Runtime/AsyncOperation/SharedWorkRegistry.cs` | V1 |
| AC-9 | 优先级传播契约 | `Assets/NextAsset/Runtime/AsyncOperation/SharedWorkRegistry.cs` | V1 |
| REQ-12 | 工具契约 | `Assets/NextAsset/Runtime/Utility/BufferWriter.cs` | V1 |
| AC-14 | 工具契约 | `Assets/NextAsset/Runtime/Utility/BufferReader.cs` | V1 |
| REQ-13 | 工具契约 | `Assets/NextAsset/Runtime/Utility/CRC32.cs` | V1 |
| AC-15 | 工具契约 | `Assets/NextAsset/Runtime/Utility/CRC32.cs` | V1 |
| REQ-14 | 工具契约 | `Assets/NextAsset/Runtime/Utility/NextLogger.cs` | V1 |
| REQ-15 | 程序集与命名空间 | `Assets/NextAsset/Runtime/NextAsset.Runtime.asmdef` | V3 |

## 回归风险

- 本切片为绿地代码，无既有行为可回归；风险集中在对后续切片的契约外溢。
- 观察方式：后续切片实施时若需要修改本切片契约，必须递增本设计版本而非就地改写。
- 老化上限与车道判定的边界值需在测试中固定，避免后续调参破坏「普通项不得越入 VIP」的保证。

## 版本 3 变更（2026-10-15：审查发现修复）

- **`SharedWorkRegistry.ReleaseRequester` 改为幂等**：未登记的请求者不抛异常、不做任何事。原因：释放由生命周期回调在帧推进中调用（加载切片 `BundleCache.Unload` ← `Tick`／`ForceUnloadUnused`），且包加载器卸载后可被复用（复用路径不再重复登记），若保持抛异常会从每帧 Tick 抛出并打断整帧。REQ-9／AC-8 的「释放后重算、请求者归零移除登记」语义不变，`PrioritySchedulingTests` 原有断言全部保持通过。
