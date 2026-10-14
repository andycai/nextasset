---
artifact_type: plan
feature_id: nextasset-build-toolchain
version: 4
status: derived
design: .mozi/work/artifacts/nextasset/2026-10-14-build-toolchain-design.md
design_version: 4
---

# 计划：BuildToolchain（资源收集、打包构建与编辑器模拟清单）

## 任务单元序列

### T-01 定义收集配置资产与规则枚举

- 目标：用集中式可序列化配置描述收集组与其规则。
- 前置依赖：foundation 计划 T-01、manifest 计划 T-01。
- 范围：`Assets/NextAsset/Editor/Collector/CollectorConfig.cs`、`Assets/NextAsset/Editor/Collector/CollectorRule.cs`。
- 做法：新建编辑器程序集与配置资产类型；收集组字段含名称、启用标志、收集路径或通配模式、打包策略、寻址规则、寻址前缀、忽略模式、标签；规则以枚举定义三种打包策略与三种寻址规则并提供求值入口。
- 完成定义 DoD：可在编辑器中创建一个配置资产并添加收集组；枚举取值数量与设计一致（打包策略 3 种、寻址规则 3 种）。
- 验证：VS4 编译通过并由 CollectorTests 断言枚举取值。

### T-02 实现三种打包策略

- 目标：把一组资源按策略划分为包集合。
- 前置依赖：T-01。
- 范围：`Assets/NextAsset/Editor/Collector/BundlePackStrategies.cs`。
- 做法：整目录一包取组名作包名并收全部资源；每资源一包取资源相对路径把 `/` 替换为 `_` 作包名；按目录层级合并取资源相对路径第一级目录名作包名并合并同组资源。
- 完成定义 DoD：三种策略分别对同一组测试资源产出的包划分符合定义，包数与包内资源集合可断言。
- 验证：VS4，由 CollectorTests 断言 AC-1、AC-2、AC-3。

### T-03 实现依赖闭包与收集失败检测

- 目标：把收集范围外被依赖的资源纳入，并检测循环依赖与空组。
- 前置依赖：T-02。
- 范围：`Assets/NextAsset/Editor/Collector/DependencyCollector.cs`。
- 做法：对收集到的资源求直接依赖并递归展开，把范围外资源一并纳入并标记来源；以有向图检测环，出现环时返回参与环的资源路径列表；收集组启用但未收集到任何资源时返回空组错误。
- 完成定义 DoD：范围外被依赖资源出现在结果中；构成环的测试资源集合返回非空环列表；空组返回空组错误。
- 验证：VS4，由 CollectorTests 断言 AC-4、AC-5。

### T-04 实现采集主流程与失败短路

- 目标：把配置求值为收集中间结果，冲突或错误时短路且不写任何产物。
- 前置依赖：T-03。
- 范围：`Assets/NextAsset/Editor/Collector/CollectorRunner.cs`、`Assets/NextAsset/Editor/Collector/CollectResult.cs`。
- 做法：按组过滤资源、应用忽略模式、求保依赖闭包、按策略分包、按寻址规则生成寻址键、执行冲突检测；任一步失败即返回失败结果并携带可定位描述，不进入写出阶段。
- 完成定义 DoD：忽略模式命中的资源不出现在结果的任何包中；寻址冲突时返回失败且描述含冲突键；成功时结果含资源集合、包划分、寻址键与依赖关系。
- 验证：VS4，由 CollectorTests 断言 AC-6、AC-14。

### T-05 实现构建管线执行与产物写出

- 目标：由收集结果产出包体、真机清单、版本记录与包哈希文件。
- 前置依赖：T-04。
- 范围：`Assets/NextAsset/Editor/Build/BuildPipelineRunner.cs`、`Assets/NextAsset/Editor/Build/ManifestWriter.cs`。
- 做法：调用可脚本化构建管线按包划分产出包体；按收集结果填充清单模型并写出真机清单（不含资源工程路径与资源标识）；写出版本记录与包哈希文件；构建失败时不写出任何运行期产物。
- 完成定义 DoD：一次成功构建后四类运行期产物文件同时存在且清单可被运行时读取；构建失败时输出目录不出现新的运行期产物。
- 验证：VS4，由 CollectorTests 断言 AC-7。

### T-06 实现模拟清单写出与真机清单一致性

- 目标：由同一收集结果写出编辑器模拟清单，并携带工程路径字段。
- 前置依赖：T-05。
- 范围：`Assets/NextAsset/Editor/Build/ManifestWriter.cs`。
- 做法：复用清单模型与序列化器，在模拟清单中额外填充资源工程路径与资源标识；用同一收集结果分别写出真机清单与模拟清单，供一致性对比。
- 完成定义 DoD：对同一收集结果，两份清单的寻址键集合与包依赖关系逐项一致；模拟清单包含工程路径字段而真机清单不包含。
- 验证：VS4，由 SimulateManifestTests 断言 AC-10。

### T-07 实现模拟清单缓存与失效

- 目标：模拟清单缓存于工程本地目录，按资源时间戳失效。
- 前置依赖：T-06。
- 范围：`Assets/NextAsset/Editor/Simulate/SimulateManifestCache.cs`。
- 做法：缓存文件按包名命名，内容含模拟清单字节与本次收集涉及资源的最后修改时间集合；读取时比对当前时间戳全部未变则复用，任一变化则重建；首次生成耗时写入日志。
- 完成定义 DoD：未修改任何资源时第二次读取命中缓存；修改一个资源后读取触发重建且内容反映修改。
- 验证：VS4，由 SimulateManifestTests 断言 AC-11。

### T-08 实现冗余依赖报告

- 目标：列出被两个及以上包共同依赖的资源。
- 前置依赖：T-05。
- 范围：`Assets/NextAsset/Editor/Build/RedundancyReporter.cs`。
- 做法：统计每个资源被哪些包依赖，筛出所属包数大于等于二的资源，输出资源路径、所属包列表与被依赖次数；无共享资源时输出空报告但仍写出文件。
- 完成定义 DoD：存在共享资源时报告含该资源与两个所属包；无共享资源时报告为空且文件存在。
- 验证：VS4，由 ReportTests 断言 AC-8。

### T-09 实现关键资源体积报告与告警

- 目标：统计最高优先级档资源体积占比并在超阈值时告警。
- 前置依赖：T-08。
- 范围：`Assets/NextAsset/Editor/Build/CriticalBudgetReporter.cs`。
- 做法：按收集组标签筛选最高优先级档资源，统计其总体积与占全部资源体积比例；阈值取自配置；超阈值时输出告警级日志并在报告中标记。
- 完成定义 DoD：构造超阈值与未超阈值两组数据，前者输出告警且报告被标记，后者不输出告警。
- 验证：VS4，由 ReportTests 断言 AC-9。

### T-10 实现行数门禁脚本

- 目标：机械校验运行时代码与编辑器代码行数上限。
- 前置依赖：T-01。
- 范围：`Tools/ci`。
- 做法：脚本统计运行时代码与编辑器代码的物理行数；运行时上限 8000、编辑器上限 3000；运行时超限以非零状态结束，编辑器超限打印告警但以零状态结束；上限值以脚本常量集中定义。
- 完成定义 DoD：人为把上限临时调低后脚本以非零状态结束；恢复后以零状态结束；编辑器超限场景只打印告警。
- 验证：VGATE，断言 AC-12、AC-13。

### T-11 建立编辑器桥接与配置窗口

- 目标：让运行期能取得模拟清单，并提供配置审阅入口。
- 前置依赖：T-07。
- 范围：`Assets/NextAsset/Runtime/EditorBridge`、`Assets/NextAsset/Editor/CollectorWindow.cs`。
- 做法：运行期提供按包名返回模拟清单字节的入口，非编辑器模拟模式或缓存缺失时返回失败；编辑器窗口列出全部收集组及其规则并提供触发构建与重建模拟清单的按钮。
- 完成定义 DoD：窗口可打开并显示配置内容；非编辑器模拟模式下取得模拟清单返回失败结论。
- 验证：VS4 编译通过并由 SimulateManifestTests 断言失败路径。

### T-12 建立构建工具测试程序集并覆盖全部验收条件

- 目标：把 AC-1 至 AC-14 落成可运行测试。
- 前置依赖：T-11。
- 范围：`Assets/NextAsset/Tests/EditMode/BuildToolchain`。
- 做法：新建 `Assets/NextAsset/Tests/EditMode/BuildToolchain/NextAsset.BuildToolchain.Tests.asmdef`；实现 `CollectorTests.cs`、`ReportTests.cs`、`SimulateManifestTests.cs`；测试在独立临时目录下构造最小资源集合并驱动收集与构建。
- 完成定义 DoD：VS4 运行结果为全部测试通过且失败数为 0；AC-1 至 AC-14 每条至少有一个断言。
- 验证：VS4 与 VGATE。