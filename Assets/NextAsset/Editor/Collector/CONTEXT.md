# Editor/Collector（NextAsset 资源收集）

## 术语

- **收集组**：`CollectGroup`，一条声明式规则：路径或通配、打包策略、寻址规则、忽略模式与标签。
- **收集根**：组直接枚举到的资源；依赖闭包展开引入的资源不算根，二者寻址口径不同。
- **收集闭包**：`DependencyClosure`，根资源加上递归展开的直接依赖；范围外被依赖资源记录在 `CollectResult.OutOfScopeAssets`。
- **跨包共享资源**：被两个及以上包共同依赖的资源，最终只归属其中一个包，记录在 `CollectResult.SharedAssets`。

## 概述

把工程资源按配置划分成包：枚举、过滤、展开依赖、分包、求寻址键、检测冲突与包名重名，并把结果整理成 `CollectResult` 交给构建与模拟两条路径。收集不写任何产物，只产出结论。

## 使用场景

- 收集窗口「收集预览」：只读预览包划分与资源数，不写盘。
- 构建：`CollectorRunner.Run` 的结果直接喂给 `ManifestWriter` 与打包管线。
- 编辑器模拟：同一份收集结果生成模拟清单与时间戳缓存。

## 注意事项

- **不是所有工程资源都可打包**：`CollectorAssetFilter` 在枚举与依赖两侧过滤脚本、程序集、着色器片段、无扩展名与隐藏文件；绕过它会让整批 AssetBundle 构建被引擎拒绝。
- **包名必须是安全单段名**：非法包名与跨包同名不同内容都判收集失败，不做静默改写。
- **同一资源只归属一个包**：`ConsolidateSharedAssets` 按包名序保留第一个包；改动分包逻辑时必须维持这一不变量。
- **场景与普通资源必须分包**：`SplitSceneBundles` 把场景挪到 `<包名>_scenes`；纯场景组与纯资源组的名字不变。
- **寻址冲突只在同层判定**：收集根的键之间冲突即失败；依赖使用完整路径寻址，收集根可以覆盖依赖已登记的键，反过来不行。
- **显式映射文件缺失即失败**：`CollectorMappingFile.Load` 返回 `null` 表示文件缺失（判定 `MissingMappingFile`），内容非法直接抛异常，不返回半份映射。

## 经验教训

- 曾经把依赖闭包直接当作包内容，真实构建时才发现共享资源进两个包会让引擎拒绝整批构建；结论与替代方案见 `.mozi/knowledge/agent-notes/implemented/architecture/2026-10-19-assetbundle-composition-constraints.md`。
- 收集失败与构建失败必须区分：收集失败时后续产物一步都不该写，构建侧据此保留上一次输出。
