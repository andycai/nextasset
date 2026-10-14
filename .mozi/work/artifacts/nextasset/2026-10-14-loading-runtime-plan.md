---
artifact_type: plan
feature_id: nextasset-loading-runtime
version: 1
status: derived
design: .mozi/work/artifacts/nextasset/2026-10-14-loading-runtime-design.md
design_version: 1
---

# 计划：LoadingRuntime（包缓存、句柄、加载 API 与运行模式）

## 任务单元序列

### T-01 定义句柄基类与句柄状态

- 目标：让全部句柄具备统一的有效性、状态、进度、错误与释放。
- 前置依赖：foundation 计划 T-07、manifest 计划 T-01、file-access 计划 T-01、build-toolchain 计划 T-01。
- 范围：`Assets/NextAsset/Runtime/Loading/HandleBase.cs`。
- 做法：句柄持有提供者引用；公开是否有效、是否完成、状态、错误描述、进度、释放；释放幂等，重复释放不抛异常；无效句柄的加载结果为失败结论。
- 完成定义 DoD：释放两次不抛异常；无效句柄读取结果为失败且错误非空。
- 验证：VS5E，由 ReferenceCountingTests 断言。

### T-02 定义提供者基类与按寻址键共享

- 目标：同一寻址键的多次加载复用一个提供者，句柄各自创建。
- 前置依赖：T-01。
- 范围：`Assets/NextAsset/Runtime/Loading/ProviderBase.cs`。
- 做法：提供者以寻址键为共享键；持有对包加载器的引用集合与句柄集合；创建句柄时增加引用计数，释放句柄时减少；提供者引用归零后释放对包加载器的引用；提供者向上报有效优先级。
- 完成定义 DoD：同一寻址键连续两次加载得到两个句柄但共享同一提供者；释放一个句柄后提供者仍存活。
- 验证：VS5E，由 ReferenceCountingTests 断言 AC-1。

### T-03 实现包加载器与引擎请求优先级透传

- 目标：按包共享加载器，引用计数归零进入待卸载，且引擎异步请求优先级等于调用方传入值。
- 前置依赖：T-02。
- 范围：`Assets/NextAsset/Runtime/Loading/BundleLoader.cs`、`Assets/NextAsset/Runtime/Loading/LoadBundleOperation.cs`。
- 做法：包加载器按包名唯一；持有对来源的读取与引擎包创建请求；创建请求与资源加载请求的优先级字段赋值为调用方传入值，不得使用固定常量；提供者引用增加与减少时更新包加载器引用计数。
- 完成定义 DoD：两次不同优先级的加载请求，其引擎层请求对象的优先级字段分别等于传入值；同一个包被两个提供者引用时只加载一次。
- 验证：VS5E，由 PriorityPassthroughTests 断言 AC-2、AC-13、AC-14。

### T-04 实现包缓存与延迟卸载时间窗

- 目标：引用归零后延迟真实时间卸载，窗口内回访取消卸载，窗口为零立即卸载。
- 前置依赖：T-03。
- 范围：`Assets/NextAsset/Runtime/Loading/BundleCache.cs`、`Assets/NextAsset/Runtime/Loading/LoadingSettings.cs`。
- 做法：包加载器引用归零时记录归零时刻并加入待卸载集合；每帧检查待卸载集合，超过时间窗的项执行卸载；窗口内被再次引用则移出集合并清除计时；时间窗取自加载设置，默认 30 秒，零表示立即卸载。
- 完成定义 DoD：窗口内回访不触发新的读取；超窗回访触发一次新的读取；窗口为零时释放后立即卸载。
- 验证：VS5E，由 ReferenceCountingTests 断言 AC-3、AC-4、AC-5。

### T-05 实现强制清理与场景钩子

- 目标：提供兜底清理入口，并在场景卸载时收紧时间窗。
- 前置依赖：T-04。
- 范围：`Assets/NextAsset/Runtime/Loading/BundleCache.cs`。
- 做法：强制清理按未使用顺序回收全部引用计数为零的包加载器；订阅场景卸载通知，收到时把待卸载集合全部立即结算；未释放句柄的包保持加载。
- 完成定义 DoD：强制清理后被引用的包仍加载、未被引用的包被回收；收到场景通知后已归零的包不经等待即被回收。
- 验证：VS5E，由 ReferenceCountingTests 断言 AC-6、AC-7。

### T-06 实现加载准入与 VIP 槽位

- 目标：包加载准入按有效优先级发放名额并执行磁盘加载 VIP 硬预留。
- 前置依赖：T-05。
- 范围：`Assets/NextAsset/Runtime/Loading/LoadBundleOperation.cs`。
- 做法：包加载操作以有效优先级注册到基础切片的调度器；准入额度取加载设置中的并发上限与 VIP 预留槽位，默认并发 8、预留 1；预留槽空闲时不借给普通请求；有效优先级取关联提供者最大值并继承依赖它的包加载器。
- 完成定义 DoD：并发普通包加载数不超过并发上限减预留；关键优先级加载在预留槽可用时立即启动；共享包的有效优先级等于关联提供者最大值。
- 验证：VS5E，由 PriorityPassthroughTests 断言 AC-8、AC-9、AC-15。

### T-07 实现单资源、子资源与全部资源加载

- 目标：提供三类资源句柄并正确反映引擎加载结果。
- 前置依赖：T-06。
- 范围：`Assets/NextAsset/Runtime/Loading/AssetHandle.cs`、`Assets/NextAsset/Runtime/Loading/SubAssetsHandle.cs`、`Assets/NextAsset/Runtime/Loading/AllAssetsHandle.cs`。
- 做法：单资源句柄加载主资源；子资源句柄加载资源包含的全部子资源；全部资源句柄加载包内全部资源；三者均以寻址键为入口，加载失败时置失败并携带错误描述。
- 完成定义 DoD：子资源句柄返回的子资源数量与实际包含数量一致；不存在的寻址键返回失败句柄且错误非空。
- 验证：VS5P 与 VS5E，由 LoadingSmokeTests 断言 AC-8、AC-12。

### T-08 实现场景加载、激活与卸载

- 目标：支持延迟激活与卸载失效。
- 前置依赖：T-07。
- 范围：`Assets/NextAsset/Runtime/Loading/SceneHandle.cs`。
- 做法：场景加载接受加载模式与激活时机；延迟激活时加载完成后等待显式允许；允许后进入激活状态；卸载后句柄失效，再次读取场景对象得到失败结论。
- 完成定义 DoD：延迟激活下调用方允许前场景未激活，允许后已激活；卸载后句柄失效。
- 验证：VS5P，由 LoadingSmokeTests 断言 AC-9、AC-10。

### T-09 实现实例化入口

- 目标：从资源句柄同步与异步实例化对象。
- 前置依赖：T-08。
- 范围：`Assets/NextAsset/Runtime/Loading/AssetHandle.cs`。
- 做法：实例化接受父节点与世界坐标保持选项；句柄无效或资源为空时返回失败结论；实例不持有包引用，句柄释放后实例仍可用。
- 完成定义 DoD：实例化后实例存在且与源资源对应；释放句柄后实例仍可用且不阻止包回收。
- 验证：VS5P，由 LoadingSmokeTests 断言 AC-11。

### T-10 实现包门面与三种运行模式装配

- 目标：按模式装配清单来源与文件来源，并提供加载 API。
- 前置依赖：T-09。
- 范围：`Assets/NextAsset/Runtime/Package/ResourcePackage.cs`、`Assets/NextAsset/Runtime/Package/EPackageMode.cs`、`Assets/NextAsset/Runtime/Package/PackageInitializeOperation.cs`。
- 做法：初始化接受模式枚举与包名；编辑器模拟取编辑器来源与编辑器模拟清单提供者；离线取内置来源与内置清单；联机取内置加沙盒或平台来源并优先沙盒清单、回落内置；初始化完成后模式不可切换。
- 完成定义 DoD：编辑器模拟模式可加载资源且不产生包体文件；离线模式不访问网络即完成加载；同一寻址键在三种模式下解析到同一资源条目。
- 验证：VS5P，由 LoadingSmokeTests 断言 AC-16、AC-17。

### T-11 实现多包注册与销毁

- 目标：多个包实例相互隔离，销毁单个包不影响其他包。
- 前置依赖：T-10。
- 范围：`Assets/NextAsset/Runtime/Package/NextAssetSystem.cs`、`Assets/NextAsset/Runtime/Package/PackageDestroyOperation.cs`。
- 做法：注册表按包名维护包实例；同名重复创建的处置方式固定为返回既有实例并由测试固定该行为；销毁包释放该包全部提供者、包加载器与句柄，并从注册表移除；其他包状态不变。
- 完成定义 DoD：两个包各自用相同寻址键加载同名资源时结果不串包；销毁一个包后另一个包仍可加载。
- 验证：VS5E，由 MultiPackageTests 断言 AC-18、AC-19。

### T-12 建立加载测试程序集并覆盖全部验收条件

- 目标：把 AC-1 至 AC-19 落成可运行测试。
- 前置依赖：T-11。
- 范围：`Assets/NextAsset/Tests/EditMode/Loading`、`Assets/NextAsset/Tests/PlayMode/Loading`。
- 做法：新建 `Assets/NextAsset/Tests/EditMode/Loading/NextAsset.Loading.Tests.asmdef` 与 `Assets/NextAsset/Tests/PlayMode/Loading/NextAsset.Loading.PlayMode.Tests.asmdef`；实现 `ReferenceCountingTests.cs`、`PriorityPassthroughTests.cs`、`MultiPackageTests.cs`、`LoadingSmokeTests.cs`；EditMode 测试使用可注入时钟与替身来源，PlayMode 测试使用编辑器模拟模式加载真实资源。
- 完成定义 DoD：VS5E 与 VS5P 运行结果为全部测试通过且失败数为 0；AC-1 至 AC-19 每条至少有一个断言。
- 验证：VS5E 与 VS5P。