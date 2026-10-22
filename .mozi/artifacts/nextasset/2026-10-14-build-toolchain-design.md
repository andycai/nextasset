---
artifact_type: design
feature_id: nextasset-build-toolchain
version: 4
status: approved
approved_at: 2026-10-14T14:35:24Z
frd: .mozi/work/artifacts/nextasset/2026-10-14-build-toolchain-frd.md
frd_version: 1
depends_on:
  - nextasset-foundation
  - nextasset-manifest
allowed_paths:
  - Assets/NextAsset/Editor
  - Assets/NextAsset/Runtime/EditorBridge
  - Assets/NextAsset/Tests/EditMode/BuildToolchain
  - Tools/ci
verification:
  - `"/Applications/Unity/Unity.app/Contents/MacOS/Unity" -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode -testFilter NextAsset.BuildToolchain -testResults "$PWD/Logs/build-editmode.xml" -logFile "$PWD/Logs/build-editmode.log"`
  - `python3 Tools/ci/check_line_budget.py`
---

# 设计：BuildToolchain（资源收集、打包构建与编辑器模拟清单）

## 上游引用

- FRD：`.mozi/work/artifacts/nextasset/2026-10-14-build-toolchain-frd.md`（版本 1）
- 切片标识：`nextasset-build-toolchain`
- 前置设计：`nextasset-foundation`、`nextasset-manifest`

## 架构决策

### 决策 1：收集是数据，打包是函数

收集规则以可序列化配置对象集中保存（目录或通配模式、打包策略、寻址规则、忽略规则、标签）。打包策略与寻址规则是固定枚举加求值函数，不做插件接口。

- **否决：可插拔规则接口**。规则集合已固定为三种打包策略与三种寻址规则，接口只会增加间接层。
- **否决：逐文件 Inspector 标记**。规模上升后不可审阅、不可复现。

### 决策 2：依赖闭包在收集阶段展开，不在构建阶段补救

收集阶段先求被收集资源的直接依赖闭包，把收集范围外但被依赖的资源一并纳入；构建阶段只面对完整资源集合。这样循环依赖与寻址冲突都能在写包体之前判定失败。

### 决策 3：真实构建与编辑器模拟共用收集结果

一次收集产出中间结果（资源集合、包划分、寻址键、依赖关系）。真实构建消费它写包体与清单；编辑器模拟消费它写模拟清单。两条路径不重复实现寻址与依赖逻辑。

### 决策 4：模拟清单携带工程路径字段，真机清单不携带

模拟清单在清单模型基础上额外填充资源工程路径与资源标识，供编辑器按路径直读；真机清单只写运行期必需字段。二者共用同一清单模型与序列化器，由构建目标决定填充哪些字段。

### 决策 5：模拟清单缓存以资源时间戳为失效依据

缓存记录本次收集涉及资源的最后修改时间集合；进入编辑器运行时比对当前时间戳，全部未变则复用缓存，任一变化则重建。

### 决策 6：冗余与关键资源体积以报告形式输出，不改变包划分

报告在构建结束后生成并写文件，同时打印到构建日志。构建流程不因报告内容调整包结构。

## 接口/数据/行为契约

### 收集配置契约

配置文件为编辑器资产，包含若干收集组；每组包含：名称、启用标志、收集路径或通配模式、打包策略、寻址规则、寻址前缀、忽略模式、标签。配置变更即视为资源集合变更，需重建模拟清单。

### 打包策略契约

- 整目录一包：该组收集到的全部资源进入一个包，包名取组名。
- 每资源一包：每个资源单独成包，包名取资源相对路径。
- 按目录层级合并：按资源相对路径的第一级目录分组合并，包名取该目录名。
- 按目录层级合并：按资源相对路径的第一级目录分组合并，包名取该目录名。
- 包名规范：三种策略产出的包名都必须是安全单段名——非空、不含 `/` 与 `\`、不含双点。整目录一包取组名；按目录层级合并取第一级目录名；每资源一包取资源相对路径并把 `/` 替换为 `_`（保留扩展名，避免同一目录内同基名不同类型的资源被并成同一个包名）。收集阶段校验包名合法性并检测跨包重名，违反即收集失败，不做静默改写。
- 包产物文件名必须正好等于包名：不追加扩展名、不做二次改写。该约定与 manifest 设计一致，下载与加载切片据此以包名定位包文件。
- 写入 `BundleEntry.FileHash` 时必须使用 manifest 设计规定的哈希口径（CRC32，8 位小写十六进制文本）；与下载切片的校验口径必须一致，否则所有包在下载校验阶段失败。

### 寻址规则契约

- 去扩展名相对路径：取资源相对工程根目录的路径，去掉扩展名。
- 前缀重写：在去扩展名相对路径基础上按组配置的映射前缀替换。
- 显式映射：读取映射文件，命中则使用映射值，未命中回落到去扩展名相对路径。

所有寻址结果统一转为小写；同一批次内重复键判定为冲突。

### 收集失败契约

以下情况构建判定失败并输出可定位的描述：循环依赖、寻址冲突、空收集组、映射文件缺失。失败时不写出任何包体或清单文件。

### 构建产物契约

一次成功构建写出：包体文件、清单文件、版本记录文件、包哈希文件、冗余报告、关键资源体积报告。前四项为运行期产物，后两项为人类可读证据。

### 冗余报告契约

列出被两个及以上包共同依赖的资源：资源路径、所属包列表、被依赖次数。无共享资源时报告为空但仍写出。

### 关键资源体积契约

按收集组标签统计最高优先级档资源的总体积与占比，写入报告；占比超过配置阈值时输出告警级别日志并标记报告。

### 模拟清单契约

- 复用清单模型与序列化器，额外填充资源工程路径与资源标识。
- 与真机清单对同一收集结果产出的寻址键集合与包依赖关系必须一致。
- 缓存位于工程本地缓存目录下的框架子目录，按包名分文件；缓存内容包含模拟清单字节与资源时间戳集合。

### 编辑器桥接契约

运行期提供编辑器模拟清单提供者：在编辑器模拟模式下按包名给出模拟清单字节。未处于编辑器模拟模式或缓存缺失时返回失败，由加载切片决定回退行为。

### 行数门禁契约

门禁脚本统计运行时代码行数与编辑器代码行数：运行时超出上限以非零状态结束；编辑器超出上限打印告警但以零状态结束。上限值取自脚本内常量，与设计约束一致。

三个运行时预算按目录区分：平台适配目录为 `Assets/NextAsset/Runtime/Platforms`（注意目录名是复数 `Platforms`），运行时核心 = 运行时总计减去平台适配目录；核心上限 7200、平台适配上限 800、总计上限 8000。三个上限各自独立判定，任一超出即以非零状态结束。

## 文件地图

| 文件 | 职责 |
|---|---|
| `Assets/NextAsset/Editor/Collector/CollectorConfig.cs` | 收集配置资产：收集组与字段定义 |
| `Assets/NextAsset/Editor/Collector/CollectorRule.cs` | 打包策略与寻址规则的枚举与求值入口 |
| `Assets/NextAsset/Editor/Collector/BundlePackStrategies.cs` | 三种打包策略实现 |
| `Assets/NextAsset/Editor/Collector/DependencyCollector.cs` | 依赖闭包展开、循环依赖与空组检测 |
| `Assets/NextAsset/Editor/Collector/CollectorRunner.cs` | 收集主流程与失败短路 |
| `Assets/NextAsset/Editor/Collector/CollectResult.cs` | 收集中间结果：资源、包划分、寻址键、依赖 |
| `Assets/NextAsset/Editor/Build/BuildPipelineRunner.cs` | 调用可脚本化构建管线执行打包 |
| `Assets/NextAsset/Editor/Build/ManifestWriter.cs` | 按收集结果写出真机清单与模拟清单 |
| `Assets/NextAsset/Editor/Build/RedundancyReporter.cs` | 冗余依赖报告生成 |
| `Assets/NextAsset/Editor/Build/CriticalBudgetReporter.cs` | 关键资源体积占比报告与告警 |
| `Assets/NextAsset/Editor/Simulate/SimulateManifestCache.cs` | 模拟清单缓存读写与时间戳失效 |
| `Assets/NextAsset/Editor/CollectorWindow.cs` | 收集配置审阅与构建入口窗口 |
| `Assets/NextAsset/Runtime/EditorBridge/SimulateManifestProvider.cs` | 运行期编辑器模拟清单提供者 |
| `Tools/ci/check_line_budget.py` | 运行时与编辑器代码行数门禁脚本 |
| `Assets/NextAsset/Tests/EditMode/BuildToolchain/NextAsset.BuildToolchain.Tests.asmdef` | 测试程序集定义 |
| `Assets/NextAsset/Tests/EditMode/BuildToolchain/CollectorTests.cs` | 三种打包策略、忽略规则、依赖闭包与失败路径 |
| `Assets/NextAsset/Tests/EditMode/BuildToolchain/ReportTests.cs` | 冗余报告与关键资源体积报告 |
| `Assets/NextAsset/Tests/EditMode/BuildToolchain/SimulateManifestTests.cs` | 模拟清单与真机清单一致性、缓存失效 |

## 执行边界

- `allowed_paths`：`Assets/NextAsset/Editor`、`Assets/NextAsset/Runtime/EditorBridge`、`Assets/NextAsset/Tests/EditMode/BuildToolchain`、`Tools/ci`
- `depends_on`：`nextasset-foundation`、`nextasset-manifest`
- `verification`：VS4 运行构建工具的 EditMode 测试；VGATE 运行行数门禁。
- 版本 4 变更：明确行数门禁的平台适配目录为 `Runtime/Platforms`（复数），核心行数 = 运行时总计 − 平台适配，三个上限独立判定。
- 版本 3 变更：规定包名为安全单段名（每资源一包把 `/` 替换为 `_`），包产物文件名等于包名（不追加扩展名），并明确文件哈希使用 manifest 设计的 CRC32 口径。
- 版本 2 变更：验证命令移除 `-quit`（Unity Test Framework 1.1.33 下 `-quit` 与 `-runTests` 互斥，编辑器会在测试执行前退出，导致退出码 0 但不执行任何测试、也不产出结果文件）。

## 需求与验收映射

| 需求/验收 | 契约 | 路径 | 验证 |
|---|---|---|---|
| REQ-1 | 收集配置契约 | `Assets/NextAsset/Editor/Collector/CollectorConfig.cs` | VS4 |
| REQ-2 | 打包策略契约 | `Assets/NextAsset/Editor/Collector/BundlePackStrategies.cs` | VS4 |
| AC-1 | 打包策略契约 | `Assets/NextAsset/Editor/Collector/BundlePackStrategies.cs` | VS4 |
| AC-2 | 打包策略契约 | `Assets/NextAsset/Editor/Collector/BundlePackStrategies.cs` | VS4 |
| AC-3 | 打包策略契约 | `Assets/NextAsset/Editor/Collector/BundlePackStrategies.cs` | VS4 |
| REQ-3 | 收集配置契约 | `Assets/NextAsset/Editor/Collector/CollectorConfig.cs` | VS4 |
| REQ-4 | 依赖闭包 | `Assets/NextAsset/Editor/Collector/DependencyCollector.cs` | VS4 |
| AC-4 | 依赖闭包 | `Assets/NextAsset/Editor/Collector/DependencyCollector.cs` | VS4 |
| REQ-5 | 收集失败契约 | `Assets/NextAsset/Editor/Collector/DependencyCollector.cs` | VS4 |
| AC-5 | 收集失败契约 | `Assets/NextAsset/Editor/Collector/DependencyCollector.cs` | VS4 |
| REQ-6 | 收集失败契约 | `Assets/NextAsset/Editor/Collector/CollectorRunner.cs` | VS4 |
| AC-6 | 收集失败契约 | `Assets/NextAsset/Editor/Collector/CollectorRunner.cs` | VS4 |
| REQ-7 | 构建产物契约 | `Assets/NextAsset/Editor/Build/ManifestWriter.cs` | VS4 |
| AC-7 | 构建产物契约 | `Assets/NextAsset/Editor/Build/ManifestWriter.cs` | VS4 |
| REQ-8 | 冗余报告契约 | `Assets/NextAsset/Editor/Build/RedundancyReporter.cs` | VS4 |
| AC-8 | 冗余报告契约 | `Assets/NextAsset/Editor/Build/RedundancyReporter.cs` | VS4 |
| REQ-9 | 关键资源体积契约 | `Assets/NextAsset/Editor/Build/CriticalBudgetReporter.cs` | VS4 |
| AC-9 | 关键资源体积契约 | `Assets/NextAsset/Editor/Build/CriticalBudgetReporter.cs` | VS4 |
| REQ-10 | 模拟清单契约 | `Assets/NextAsset/Editor/Simulate/SimulateManifestCache.cs` | VS4 |
| AC-10 | 模拟清单契约 | `Assets/NextAsset/Editor/Build/ManifestWriter.cs` | VS4 |
| REQ-11 | 模拟清单契约 | `Assets/NextAsset/Editor/Build/ManifestWriter.cs` | VS4 |
| REQ-12 | 模拟清单契约 | `Assets/NextAsset/Editor/Simulate/SimulateManifestCache.cs` | VS4 |
| AC-11 | 模拟清单契约 | `Assets/NextAsset/Editor/Simulate/SimulateManifestCache.cs` | VS4 |
| REQ-13 | 行数门禁契约 | `Tools/ci/check_line_budget.py` | VGATE |
| AC-12 | 行数门禁契约 | `Tools/ci/check_line_budget.py` | VGATE |
| AC-13 | 行数门禁契约 | `Tools/ci/check_line_budget.py` | VGATE |
| AC-14 | 收集配置契约 | `Assets/NextAsset/Editor/Collector/CollectorRunner.cs` | VS4 |

## 回归风险

- 收集结果的包划分直接决定下载体积与更新影响面；收集逻辑变更会使既有用户已下载资源失效。观察方式：对同一份配置重复构建，比对包划分与寻址键集合。
- 模拟清单与真机清单的一致性依赖两条路径共用收集结果；若后续有人在其中一条路径上加特例，一致性断言会失败。
- 行数门禁的阈值是机械约束，调高阈值等同于放宽本方案的规模目标，需在设计中显式记录。