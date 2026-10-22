# 墨子 (Mozi) — 项目架构与稳定事实

> 本文件由目标项目拥有：`copy` 只写一次，之后归你改。记录源码无法推导的稳定事实。

## 写什么

一行一条 `- **主题：** 内容`，一条只讲一个事实：模块与包的所有权、依赖方向、不允许出现的边；长期不变的约束（协议语义、持久化格式、安全不变式、部署拓扑）；只有长期维护者才知道的「为什么长这样」。引用代码写符号名不写行号（行号会漂移）；引用数字带时间锚（`截至 2026-10`），否则改写成取数命令。

## 不写什么

源码、测试或 `git log` 能直接读出的调用链与函数签名；会随时间漂移的计数、耗时与文件清单；待办与方案权衡（归 Agent Note）；沟通人格与偏好（归 [`USER.md`](USER.md)）、工具怪癖（归 [`MEMORY.md`](MEMORY.md)）。

## 验证入口

> 填具体命令与判定标准，不写结果与耗时。

- **构建：** 编辑器内 `NextAsset/Builder Window` 构建，或批处理 `-batchmode -nographics -executeMethod NextAsset.Editor.Build.BuildCommand.BuildFromSettings -logFile <日志> -quit`。失败以非零退出；编译错误在日志里以 `error CS` 出现，逐条 grep 而不是只看退出码。
- **测试：** `-batchmode -nographics -runTests -testPlatform EditMode|PlayMode -testResults <xml>`（**不加** `-quit`，加了会静默空跑）。判据是解析结果 XML 的 `total/passed`，不是退出码。
- **实跑：** `Assets/Samples/Space Shooter` 下的 `SpaceShooterSmoke`、`SpaceShooterEditorSimulation` 经 `-executeMethod` 驱动；行为类 `实测` 以它为准；场景真实加载只能进 PlayMode，进不去时降级为 `推断`。

## 稳定事实

> 本节从你自己项目的源码与历史里长出来，不从模板继承；空着比照抄上游更诚实。

- **依赖方向：** `Assets/NextAsset/Runtime/` 的 asmdef 零外部引用；平台差异只允许出现在 `Runtime/Platforms/` 与 `Runtime/FileAccess/`，其余模块不含条件编译分支。`Editor/` 依赖 `Runtime/`，反向不成立。
- **包实例不共享静态状态：** `ResourcePackage` 持有自己的清单、缓存与调度视图；全局只有 `NextAssetSystem` 这一处注册表与驱动入口。新增静态字段前先问它是否会被第二个包读到。
- **调度由宿主驱动：** 框架不自建线程或协程心跳，进度靠宿主每帧调用 `NextAssetSystem.Tick` 推进；任何依赖「后台自己会跑」的设计都破坏这条前提。
- **帧驱动路径上的登记与释放必须幂等：** `BundleCache.Tick()` 与 `HandleBase.Release` 每帧都可能被调用，未登记即 no-op；抛异常会打断整帧。
- **同一资源只归属一个包：** 收集侧的 `ConsolidateSharedAssets` 保持该不变量，场景由 `SplitSceneBundles` 独立成包，脚本与着色器片段由 `CollectorAssetFilter` 排除——三条都是引擎拒绝整批构建的硬约束。
- **跨切片包产物契约：** 哈希口径为 CRC32（8 位小写十六进制，比较时大小写不敏感）；包名是安全单段名，包产物文件名恰好等于包名；清单 v2 增加命名样式与包条目 CRC32 字段，并能读 v1（按 `BundleName` 与 0 补齐）。
- **写盘安全边界：** 新增写盘入口必须先过 `BuildPaths.IsSafeToClean`；唯一例外是 `Assets/StreamingAssets/NextAsset/<包名>`。
- **模块知识：** `Assets/NextAsset/Editor/Collector/CONTEXT.md` 与 `Assets/NextAsset/Editor/Build/CONTEXT.md` 是源码无法推导的模块局部事实，改动对应模块前先读。
