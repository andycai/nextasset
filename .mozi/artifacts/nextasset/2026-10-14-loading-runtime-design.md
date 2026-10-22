---
artifact_type: design
feature_id: nextasset-loading-runtime
version: 3
status: approved
approved_at: 2026-10-14T13:49:01Z
frd: .mozi/work/artifacts/nextasset/2026-10-14-loading-runtime-frd.md
frd_version: 1
depends_on:
  - nextasset-foundation
  - nextasset-manifest
  - nextasset-file-access
  - nextasset-build-toolchain
allowed_paths:
  - Assets/NextAsset/Runtime/Loading
  - Assets/NextAsset/Runtime/Package
  - Assets/NextAsset/Tests/EditMode/Loading
  - Assets/NextAsset/Tests/PlayMode/Loading
verification:
  - `"/Applications/Unity/Unity.app/Contents/MacOS/Unity" -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode -testFilter NextAsset.Loading -testResults "$PWD/Logs/loading-editmode.xml" -logFile "$PWD/Logs/loading-editmode.log"`
  - `"/Applications/Unity/Unity.app/Contents/MacOS/Unity" -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform PlayMode -testFilter NextAsset.Loading.Smoke -testResults "$PWD/Logs/loading-playmode.xml" -logFile "$PWD/Logs/loading-playmode.log"`
---

# 设计：LoadingRuntime（包缓存、句柄、加载 API 与运行模式）

## 上游引用

- FRD：`.mozi/work/artifacts/nextasset/2026-10-14-loading-runtime-frd.md`（版本 1）
- 切片标识：`nextasset-loading-runtime`
- 前置设计：`nextasset-foundation`、`nextasset-manifest`、`nextasset-file-access`、`nextasset-build-toolchain`

## 架构决策

### 决策 1：两级共享，键不同

提供者按寻址键共享，包加载器按包共享。提供者持有对包加载器的引用，包加载器持有文件句柄与引用计数；同一寻址键的多次加载复用一个提供者并各自创建句柄。

- **否决：单级共享（只按包共享）**。同一寻址键的重复加载会产生多份提供者状态，进度与错误各算各的。
- **否决：每次加载都新建提供者**。同一资源的重复加载会重复调用引擎加载接口。

### 决策 2：延迟卸载以真实时间计时，队列集中管理

包加载器在引用归零时记录归零时刻并进入待卸载集合。每帧检查待卸载集合，超过时间窗的项执行回收。时间窗内被再次引用则移出待卸载集合并取消计时。

- **否决：归零立即卸载**。共享资源在界面切换等场景会被反复回访，立即卸载造成重复磁盘读取。
- **否决：默认不卸载**。会把内存回收责任完全推给业务，漏调一次即内存只增不减。

### 决策 3：优先级透传到引擎异步接口

包加载准入由基础切片的调度器按有效优先级发放，包加载器自身携带有效优先级。引擎层异步请求（包创建请求、资源加载请求、场景加载请求）的优先级一律赋值为调用方传入值。

- **否决：使用固定常量**。固定值使调用方传入的优先级在引擎层失效，与调度层的意图不一致。

### 决策 4：句柄持有提供者引用，实例化不延长包引用

句柄释放减少提供者引用计数；提供者引用归零后减少包加载器引用计数。实例化对象不持有包引用，句柄释放后实例仍可被使用，但不阻止包回收。

- **否决：实例化对象自动持有句柄**。业务容易忘记释放，且与既有对象生命周期管理习惯冲突。

### 决策 5：三种运行模式在装配期决定来源组合

- 编辑器模拟：来源为编辑器来源，清单来自编辑器模拟清单提供者，不写包体文件。
- 离线：来源为内置来源，清单来自内置目录。
- 联机：来源为内置来源加沙盒（或平台）来源，清单来自沙盒优先、内置回落。

### 决策 6：多包以实例隔离，不共享静态状态

每个包实例持有自己的清单、来源组合、调度视图与缓存集合；全局静态仅保留包注册表与驱动入口。

## 接口/数据/行为契约

### 加载 API 契约

全部加载入口接受寻址键、目标类型与优先级；返回句柄。加载不存在的键时返回失败句柄而非空引用。

句柄种类：单资源句柄、子资源句柄、全部资源句柄、场景句柄、包文件句柄。所有句柄具备：是否有效、是否完成、状态、错误描述、进度、释放。

### 场景契约

场景加载接受加载模式与激活时机参数。激活时机为延迟时，加载完成后等待调用方显式允许激活；允许后进入激活状态。场景句柄可卸载场景，卸载后句柄失效。

### 实例化契约

从单资源句柄提供同步与异步实例化，接受父节点与世界坐标保持选项。句柄无效或资源为空时返回失败结论。

### 引用计数与卸载契约

- 提供者引用计数：被多少句柄引用。
- 包加载器引用计数：被多少提供者引用。
- 包加载器引用归零进入待卸载集合，超过时间窗后回收。
- 提供强制清理入口，回收全部引用计数为零的包加载器。
- 收到场景卸载通知时收紧时间窗并立即回收已归零项。

### 优先级契约

- 调用方优先级贯穿到引擎层异步请求，数值等于传入值。
- 包加载器的有效优先级取全部关联提供者的最大值，并继承依赖它的包加载器的有效优先级。
- 磁盘加载并发上限与 VIP 预留槽位由运行时设置提供，默认并发 8、预留 1。

### 运行模式契约

三种模式在初始化时以显式枚举选择，不做自动判定。初始化完成后模式不可切换。

### 包生命周期契约

包注册表支持按包名创建、获取、销毁包实例。同一包名重复创建返回失败或既有实例（取其一并在实现中固定，测试覆盖）。销毁包实例释放该包全部提供者、包加载器与句柄，不影响其他包。

## 文件地图

| 文件 | 职责 |
| --- | --- |
| `Assets/NextAsset/Runtime/Loading/HandleBase.cs` | 句柄基类：状态、进度、错误、释放 |
| `Assets/NextAsset/Runtime/Loading/AssetHandle.cs` | 单资源句柄与实例化入口 |
| `Assets/NextAsset/Runtime/Loading/SubAssetsHandle.cs` | 子资源集合句柄 |
| `Assets/NextAsset/Runtime/Loading/AllAssetsHandle.cs` | 包内全部资源句柄 |
| `Assets/NextAsset/Runtime/Loading/SceneHandle.cs` | 场景句柄与激活、卸载 |
| `Assets/NextAsset/Runtime/Loading/ProviderBase.cs` | 提供者基类：按寻址键共享、引用计数、优先级上报 |
| `Assets/NextAsset/Runtime/Loading/BundleLoader.cs` | 包加载器：引用计数、延迟卸载、优先级继承、引擎请求优先级透传 |
| `Assets/NextAsset/Runtime/Loading/BundleCache.cs` | 包加载器集合与延迟卸载队列 |
| `Assets/NextAsset/Runtime/Loading/LoadBundleOperation.cs` | 包加载异步操作与并发准入 |
| `Assets/NextAsset/Runtime/Loading/LoadingSettings.cs` | 延迟时间窗、加载并发、VIP 预留槽位 |
| `Assets/NextAsset/Runtime/Package/ResourcePackage.cs` | 包实例：加载入口、清单、来源、缓存 |
| `Assets/NextAsset/Runtime/Package/NextAssetSystem.cs` | 全局包注册表与驱动入口 |
| `Assets/NextAsset/Runtime/Package/EPackageMode.cs` | 运行模式枚举 |
| `Assets/NextAsset/Runtime/Package/PackageInitializeOperation.cs` | 初始化：清单加载、来源装配、模式选择 |
| `Assets/NextAsset/Runtime/Package/PackageDestroyOperation.cs` | 销毁：释放全部包与句柄 |
| `Assets/NextAsset/Tests/EditMode/Loading/NextAsset.Loading.Tests.asmdef` | 测试程序集定义 |
| `Assets/NextAsset/Tests/EditMode/Loading/ReferenceCountingTests.cs` | 两级引用计数、延迟卸载、强制清理、场景钩子 |
| `Assets/NextAsset/Tests/EditMode/Loading/PriorityPassthroughTests.cs` | 优先级透传、共享最大值、依赖继承、VIP 准入 |
| `Assets/NextAsset/Tests/EditMode/Loading/MultiPackageTests.cs` | 多包隔离与销毁 |
| `Assets/NextAsset/Tests/PlayMode/Loading/NextAsset.Loading.PlayMode.Tests.asmdef` | PlayMode 测试程序集定义 |
| `Assets/NextAsset/Tests/PlayMode/Loading/LoadingSmokeTests.cs` | 编辑器模拟模式加载资源、子资源、场景与实例化 |

## 执行边界

- `allowed_paths`：`Assets/NextAsset/Runtime/Loading`、`Assets/NextAsset/Runtime/Package`、`Assets/NextAsset/Tests/EditMode/Loading`、`Assets/NextAsset/Tests/PlayMode/Loading`
- `depends_on`：`nextasset-foundation`、`nextasset-manifest`、`nextasset-file-access`、`nextasset-build-toolchain`
- `verification`：VS5E 运行加载的 EditMode 测试；VS5P 运行加载的 PlayMode 冒烟测试。
- 版本 2 变更：验证命令移除 `-quit`（Unity Test Framework 1.1.33 下 `-quit` 与 `-runTests` 互斥，编辑器会在测试执行前退出，导致退出码 0 但不执行任何测试、也不产出结果文件）。

## 需求与验收映射

| 需求/验收 | 契约 | 路径 | 验证 |
| --- | --- | --- | --- |
| REQ-1 | 加载 API 契约 | `Assets/NextAsset/Runtime/Package/ResourcePackage.cs` | VS5E |
| REQ-2 | 两级共享 | `Assets/NextAsset/Runtime/Loading/ProviderBase.cs` | VS5E |
| AC-1 | 两级共享 | `Assets/NextAsset/Runtime/Loading/ProviderBase.cs` | VS5E |
| REQ-3 | 两级共享 | `Assets/NextAsset/Runtime/Loading/BundleLoader.cs` | VS5E |
| AC-2 | 两级共享 | `Assets/NextAsset/Runtime/Loading/BundleLoader.cs` | VS5E |
| REQ-4 | 引用计数与卸载契约 | `Assets/NextAsset/Runtime/Loading/BundleLoader.cs` | VS5E |
| REQ-5 | 引用计数与卸载契约 | `Assets/NextAsset/Runtime/Loading/BundleCache.cs` | VS5E |
| AC-3 | 引用计数与卸载契约 | `Assets/NextAsset/Runtime/Loading/BundleCache.cs` | VS5E |
| AC-4 | 引用计数与卸载契约 | `Assets/NextAsset/Runtime/Loading/BundleCache.cs` | VS5E |
| REQ-6 | 引用计数与卸载契约 | `Assets/NextAsset/Runtime/Loading/BundleCache.cs` | VS5E |
| REQ-7 | 引用计数与卸载契约 | `Assets/NextAsset/Runtime/Loading/LoadingSettings.cs` | VS5E |
| AC-5 | 引用计数与卸载契约 | `Assets/NextAsset/Runtime/Loading/LoadingSettings.cs` | VS5E |
| REQ-8 | 引用计数与卸载契约 | `Assets/NextAsset/Runtime/Package/ResourcePackage.cs` | VS5E |
| AC-6 | 引用计数与卸载契约 | `Assets/NextAsset/Runtime/Package/ResourcePackage.cs` | VS5E |
| REQ-9 | 场景钩子契约 | `Assets/NextAsset/Runtime/Loading/BundleCache.cs` | VS5E |
| AC-7 | 场景钩子契约 | `Assets/NextAsset/Runtime/Loading/BundleCache.cs` | VS5E |
| REQ-10 | 加载 API 契约 | `Assets/NextAsset/Runtime/Loading/SubAssetsHandle.cs` | VS5P |
| AC-8 | 加载 API 契约 | `Assets/NextAsset/Runtime/Loading/SubAssetsHandle.cs` | VS5P |
| REQ-11 | 场景契约 | `Assets/NextAsset/Runtime/Loading/SceneHandle.cs` | VS5P |
| AC-9 | 场景契约 | `Assets/NextAsset/Runtime/Loading/SceneHandle.cs` | VS5P |
| AC-10 | 场景契约 | `Assets/NextAsset/Runtime/Loading/SceneHandle.cs` | VS5P |
| REQ-12 | 实例化契约 | `Assets/NextAsset/Runtime/Loading/AssetHandle.cs` | VS5P |
| AC-11 | 实例化契约 | `Assets/NextAsset/Runtime/Loading/AssetHandle.cs` | VS5P |
| REQ-13 | 加载 API 契约 | `Assets/NextAsset/Runtime/Loading/HandleBase.cs` | VS5E |
| AC-12 | 加载 API 契约 | `Assets/NextAsset/Runtime/Loading/HandleBase.cs` | VS5E |
| REQ-14 | 优先级契约 | `Assets/NextAsset/Runtime/Loading/LoadBundleOperation.cs` | VS5E |
| AC-13 | 优先级契约 | `Assets/NextAsset/Runtime/Loading/LoadBundleOperation.cs` | VS5E |
| REQ-15 | 优先级契约 | `Assets/NextAsset/Runtime/Loading/BundleLoader.cs` | VS5E |
| AC-14 | 优先级契约 | `Assets/NextAsset/Runtime/Loading/BundleLoader.cs` | VS5E |
| REQ-16 | 优先级契约 | `Assets/NextAsset/Runtime/Loading/LoadBundleOperation.cs` | VS5E |
| AC-15 | 优先级契约 | `Assets/NextAsset/Runtime/Loading/LoadBundleOperation.cs` | VS5E |
| REQ-17 | 运行模式契约 | `Assets/NextAsset/Runtime/Package/PackageInitializeOperation.cs` | VS5P |
| AC-16 | 运行模式契约 | `Assets/NextAsset/Runtime/Package/PackageInitializeOperation.cs` | VS5P |
| AC-17 | 运行模式契约 | `Assets/NextAsset/Runtime/Package/EPackageMode.cs` | VS5P |
| REQ-18 | 多包契约 | `Assets/NextAsset/Runtime/Package/NextAssetSystem.cs` | VS5E |
| AC-18 | 多包契约 | `Assets/NextAsset/Runtime/Package/NextAssetSystem.cs` | VS5E |
| REQ-19 | 包生命周期契约 | `Assets/NextAsset/Runtime/Package/PackageDestroyOperation.cs` | VS5E |
| AC-19 | 包生命周期契约 | `Assets/NextAsset/Runtime/Package/PackageDestroyOperation.cs` | VS5E |

## 回归风险

- 两级共享与引用计数的任何不对称都会导致包提前回收或永不回收；观察方式为引用计数测试与延迟卸载时序断言。
- 优先级透传一旦被改回固定常量，调度层与引擎层将再次不一致，且不会报错，只能靠数值断言发现。
- 延迟卸载时间窗改默认值会影响既有用户的内存与 IO 表现；改动需在设计中记录并同步测试断言。
- 运行模式的来源组合是清单与文件访问的装配点，改动会跨切片影响另两处。

## 版本 3 变更（2026-10-15：审查发现修复）

- **明确驱动契约**：宿主每帧调用 `NextAssetSystem.Tick()` 推进各包的加载准入、请求消费与延迟卸载；该入口此前无生产调用者也无测试覆盖，现已写入 `NextAssetSystem` 类注释并以 EditMode 用例覆盖（`MultiPackageTests.NextAssetSystem_Tick_DrivesRegisteredPackage`）。驱动归属仍是宿主（与 `PauseAll`、`GetPackage` 等面向宿主的公开入口同类），不引入框架自动驱动。
- **共享工作登记的登记/解除配对**：包加载器的有效优先级变化时向 `SharedWorkRegistry` 登记（`BundleLoader.RefreshPriority`），加载器卸载时解除登记（`BundleCache.Unload`）。修正此前「只登记不解除、登记随包名永久累积」的实现缺陷，使 foundation REQ-9/AC-8 在本切片真正成立；新增 `ReferenceCountingTests.LoaderUnloaded_ReleasesSharedWorkRegistration` 断言。
- **删除死代码**：`ResourcePackage.m_Time` 与 `DefaultTime()` 赋值后从未读取，删除。
- **新增依赖失败传播用例**：`ReferenceCountingTests.DependencyBundleFailure_FailsDependent` 覆盖 `RequestLoadWithDependencies` 的失败分支（此前无用例）。
