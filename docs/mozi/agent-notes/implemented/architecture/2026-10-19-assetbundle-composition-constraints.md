# Agent Note: AssetBundle 组成受引擎约束：场景独立成包、共享资源单一归属

Status: implemented

## 问题

编辑器构建把收集结果直接翻译成 `AssetBundleBuild` 列表后，真实构建暴露了三类引擎拒绝，任何一类都会让**整批**包体构建失败（不是单个包失败）：

1. 脚本资源不能进 AssetBundle——`MonoBehaviour` 的依赖闭包会带出 `.cs`，Unity 以「cannot be included into AssetBundle」拒绝；
2. 同一资源不能出现在两个包里——两个收集组的依赖闭包重叠时（共享材质、共享着色器），Unity 以「assigned to more than one AssetBundle」拒绝；
3. 场景与普通资源不能共存于同一个包里——整目录一包把 `.unity` 和它的材质依赖收进同一个包，Unity 以「Cannot mark assets and scenes in one AssetBundle」拒绝。

这三条都不是收集规则能回避的：收集器的语义是「按组展开依赖闭包并整包入组」，闭包天然跨组重叠、天然包含脚本与场景依赖。同时，清单原本只记录**直接**依赖的包下标，且不排除资源自身所在的包；一旦共享资源被挪到别的包，加载器就不知道要先加载哪个包，下载切片也会漏下依赖包。

## 决策

包体组成由构建侧按引擎规则收口，收集规则保持与资源类型无关：

- **脚本类资源不进入收集闭包与包体**：`CollectorAssetFilter` 定义不可打包扩展名（`.cs` 等脚本、程序集、`.cginc` / `.hlsl` 等着色器片段、无扩展名与隐藏文件），`AssetDatabaseCollectorSource` 在枚举与依赖两侧都调用它；`DefaultAsset`（Unity 无法识别）与光照数据同样排除。
- **同一资源只归属一个包**：`CollectorRunner` 在分组打包后执行 `ConsolidateSharedAssets`，按包名序保留第一个包、从其余包移除，并把被挪动的路径记进 `CollectResult.SharedAssets`；因此变空的包被删除，不产出零长度包体。
- **场景独立成包**：`BundlePackStrategies.SplitSceneBundles` 把混合包拆成「原包名（普通资源）」与「原包名 + `_scenes`（全部场景）」，纯场景组与纯资源组不受影响。
- **清单记录传递依赖包下标并排除自身包**：`ManifestWriter.DependencyBundleIndices` 对 `CollectResult.DependenciesByPath` 做闭包展开，`AssetEntry.DependencyBundleIndices` 因而是「加载该资源前必须就绪的全部其它包」；运行期 `ResourcePackage.RequestLoadWithDependencies` 与下载切片 `DownloaderOperation` 都按这份列表工作。
- **包体整批一次写出**：`IBundlePayloadWriter.WriteAll` 接收全部包划分、只调用一次 `BuildPipeline.BuildAssetBundles`，并校验产物与包一一对应；逐包调用会重复构建管线并丢掉批内依赖信息。

## 曾考虑的替代方案

**为什么不让包划分完全由用户手写？** 依赖闭包与场景依赖的规模使手工划分不可维护；自动闭包是收集器的核心价值（REQ-4 依赖闭包、AC-4 可解析性）。

**为什么不让 Unity 隐式收集依赖（只把根资源写进 `assetNames`）？** 那样包内容不可预知：同一份配置在不同导入状态下可能产出不同包，且 `AC-4` 要求范围外依赖可按寻址键解析并出现在清单里，隐式依赖没有清单条目。

**为什么共享资源不复制进每个包？** 体积与内存双重膨胀，下载切片也会重复下载同一份资源；共享资源单独归属一个包、其余包通过依赖引用它，符合 Unity 的共享资源语义。

**为什么不等运行期递归加载依赖包？** 需要运行期维护包依赖图与循环保护，且下载切片必须在下载前就知道完整依赖集合；在构建期算好传递闭包只做一次图遍历，两个消费方共享同一份结果。

**为什么场景不逐场景独立成包？** 多个场景同包是引擎允许的；按组聚成一个 `_scenes` 包能保持包数量稳定，也避免场景数量直接放大包数量。

## 后果

- 好处：三类引擎拒绝在构建期之前被结构性消除；真实构建样例配置（8 个包、含共享材质与场景）可以一次通过。
- 好处：清单的依赖下标对下载与加载两个消费方都是完整的，不再依赖「依赖恰好与宿主同包」这一隐含前提。
- 代价：收集结果不再严格等于「组内闭包即包内容」——共享资源与场景会被重新归属，包名也不再总能反推收集组；报告里的冗余条目因此成为解释包归属的主要依据。
- 代价：`CollectResult.SharedAssets` 与依赖下标语义是新增的跨切片契约，修改包划分逻辑时必须同步保证传递闭包正确。
- 校验：`Assets/NextAsset/Tests/EditMode/BuildToolchain/BuildPipelineTests.cs` 的 `SharedAsset_IsOwnedByOneBundleAndReferencedByDependencyIndex`、`MixedSceneAndAssets_AreSplitIntoSeparateBundles`、`AssetDatabaseSource_ExcludesScriptsFromClosure`、`CollectorAssetFilter_RejectsNonPackableExtensions` 锁定上述四条；批处理构建 `BuildCommand.BuildFromSettings` 对样例配置的成功退出是端到端证据。

## 相关内容

包文件名与哈希口径见[统一跨切片包产物契约（文件名、包名与哈希口径）](2026-10-14-unified-bundle-artifact-contract.md)；寻址只赋给收集根的规则见[寻址只赋给收集根，依赖闭包保留完整路径寻址](2026-10-16-collector-addresses-roots-only.md)。
