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
- **帧驱动归 `NextAssetSystem` 独占：** 框架自带自动驱动（编辑器编辑态挂 `EditorApplication.update`，运行态建隐藏常驻对象），`EnsureAutoDrive` 幂等自举，宿主零负担。要自己控节拍就调 `ManualTick()`——它先拆掉自动驱动再推一帧，之后由宿主每帧调；两条路互斥。自动驱生效时宿主再调 `Tick()` 会打一次警告（同帧推进两次会让准入翻倍、延迟卸载提前）。框架仍不自建线程。
- **包体在用的判据有两条：** 有提供者（`ProviderCount > 0`）或**被其它包依赖**（`DependentCount > 0`）。依赖包自身没有提供者，只看提供者计数会把它在时间窗后卸载，而依赖方仍在读它的贴图/材质；时间窗回收、强制回收与切场景回收三条路径必须同口径，`Destroy` 则无条件 `ReleaseAll`。
- **帧驱动路径上的登记与释放必须幂等：** `BundleCache.Tick()` 与 `HandleBase.Release` 每帧都可能被调用，未登记即 no-op；抛异常会打断整帧。
- **同一资源只归属一个包：** 收集侧的 `ConsolidateSharedAssets` 保持该不变量，场景由 `SplitSceneBundles` 独立成包，脚本与着色器片段由 `CollectorAssetFilter` 排除——三条都是引擎拒绝整批构建的硬约束。
- **跨切片包产物契约：** 哈希口径为 CRC32（8 位小写十六进制，比较时大小写不敏感）；包名是安全单段名，包产物文件名恰好等于包名；清单为单一版本（`PackageManifest.CurrentFormatVersion`），资源条目带独立包内加载键（`AssetEntry.AssetPath`，真机为小写完整资源路径），读取端只接受当前版本、没有兼容分支，抬版本号时全部产物必须重新构建。
- **包内加载键必须唯一：** 同一包里允许存在同名资源，用文件名加载时引擎只返回其中一个、另一条寻址键静默拿错对象；构建期由 `ManifestWriter` 的包内键唯一性校验拦住这类回归，场景也经包体加载而不是按文件名直接开场景。
- **包体供给只有一个口：** `IBundlePayloadProvider`（开始 → 轮询取字节 → 放弃）。同一个来源能交出物理路径时（可选能力 `IDirectPathPayloadProvider`，由本地目录来源实现），加载器改走引擎的路径读取，省掉「整包进托管数组」；判径只在 `LoadBundleOperation` 一处，不新增并列端口。挂了解密器时路径不可用，必须走字节。本地来源是「第一次轮询就完成」的特例；WebGL 与小游戏的内置目录是 URL，走异步取。供给方式按「内置目录是否为 URL」在运行时判定，不按条件编译分支——否则编辑器与真机会走出两条不同路径。
- **包体解密只有一个入口：** `BundleCache.TryDecryptPayload`，对所有来源统一生效；不要在来源里再挂解密，挂两处会让沙盒来源被解密两次。
- **统一驱动所有权：** `NextAssetSystem` 独占自动/手动驱动；一次 Tick 同时推进包与全局操作队列。`AsyncOperationSystem` 的驱动 API 仅委托，不另建心跳。
- **写盘安全边界：** 构建产物仅写删工程内 `Bundles/` 的子目录、`Assets/StreamingAssets/NextAsset/<包名>` 与模拟缓存子路径；拒绝链接祖先及递归目标中的链接，包名与版本必须安全单段。公开底层构建写入入口也必须校验。

- **模块知识：** `Assets/NextAsset/Editor/Collector/CONTEXT.md` 与 `Assets/NextAsset/Editor/Build/CONTEXT.md` 是源码无法推导的模块局部事实，改动对应模块前先读。
