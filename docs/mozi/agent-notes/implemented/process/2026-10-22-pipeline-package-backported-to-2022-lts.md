# Agent Note: 以版本分支把 Unity 6 的 com.unity.pipeline 回移到 2022.3

Status: implemented

## 问题

`com.unity.pipeline` 只在 Unity 6 上发布（registry 元数据里 `"unity": "6000.0"`），而本仓固定在 Unity 2022.3。把它从 registry 取下的源码直接以本地包形态引用有两类不会自愈的断裂：

- **编译面**：包按 Unity 6 的 API 编写，2022.3 缺 `UnityEngine.Analytics.IAnalytic`、`AnalyticInfoAttribute`、`EditorAnalytics.SendAnalytic`、`ConsoleWindowUtility`、`Material.rawRenderQueue`（公开形态）、`PhysicsMaterial`（Unity 6 的改名）。
- **插件元数据面**：registry 包用 `PluginImporter` 的 `serializedVersion: 3`，其 `platformData` 是「平台名 → 设置」的映射；2022.3 只写也主要认 v2，`platformData` 是 `- first: {组: 目标}` / `second: {enabled, settings}` 的列表。格式不匹配时平台启用状态与 `Exclude *` 设置会静默丢失，Roslyn 依赖的 DLL 会以「全平台启用」的默认状态进入工程。

两类断裂都不是配置问题：不修就无法在 2022.3 载入该包，也就无法用它驱动编辑器。

## 决策

`com.unity.pipeline` 是**自持的 vendor 副本**，源码位于同级仓库 `../unipackages/com.unity.pipeline`；本仓 `Packages/manifest.json` 以 `"com.unity.pipeline": "file:../../unipackages/com.unity.pipeline"` 引用它（相对 `Packages/` 解析），`Packages/packages-lock.json` 记为 `"source": "local"`。包以 `UNITY_6000_0_OR_NEWER` 分支承载 Unity 6 原路径、`#else` 分支承载 2022.3 兼容路径。升级上游时按「复制新版本覆盖 → 重放下列分叉」进行，`#if` 分支让重放成为逐条对照而不是重新发明。

分叉点清单（每处都以 `UNITY_6000_0_OR_NEWER` 或使其失效的方式保留上游代码）：

| 位置 | 2022.3 侧处理 | 为什么不能只删 |
| --- | --- | --- |
| `com.unity.pipeline/package.json` | `"unity"` 改 `2022.3` | 2022.3 按版本不兼容拒绝载入该包 |
| `Runtime/Unity.Pipeline.asmdef` | 移除 `Unity.InputSystem` 强引用 | 引用了不存在的 asmdef 会让整个 `Unity.Pipeline` 程序集不编译；工程用 legacy input，代码本身已在 `#if ENABLE_INPUT_SYSTEM` 与 `PIPELINE_HAS_INPUT_SYSTEM_PACKAGE` 之下 |
| `Runtime/Plugins/CodeAnalysis/*.dll.meta` | v3 映射改 v2 列表（`Any` 独占 `Exclude *` 设置项、平台按 `Standalone:`/`Windows Store Apps:` 组名映射） | 直接沿用 v3 会丢掉 Editor/标准平台启用状态 |
| `Editor/PipelineAnalyticsCompat.cs` | 复刻 `IAnalytic`/`AnalyticInfoAttribute`，并以 `EditorAnalytics.RegisterEventWithLimit`/`SendEventWithLimit` 实现对 `PipelineAnalytics.s_Send` 的注入 | 删掉 analytics 会静默失去上报，且升级后无处可寻 |
| `Editor/Console/EditorConsoleGroundTruth.cs` | 反射 `UnityEditor.LogEntries.GetCountsByType`（2022.3 中该类型 internal）取代 `ConsoleWindowUtility.GetConsoleLogCounts`；`consoleLogsChanged` 订阅整段不参与编译 | 采样循环是主路径，事件订阅只缩短等待，缺它不影响正确性 |
| `Editor/Commands/Materials/MaterialCommands.cs` | `RawRenderQueue` 反射内部属性 `Material.rawRenderQueue` | 公开的 `Material.renderQueue` 会把「继承」解析成 shader 队列，永远不返回 `-1`，破坏 `set_material_properties renderQueue:-1` 的往返契约 |
| `Editor/Commands/Assets/AssetCommands.cs` | `using PhysicsMaterial = UnityEngine.PhysicMaterial;` 别名 | 调用点保持上游拼写，只有落点随版本变 |

插件 meta 的 v2 转换只对 `Runtime/Plugins/CodeAnalysis/` 下 5 个 DLL 做；`Runtime/Analyzers/IlInterpreterAnalyzer.dll.meta` 上游已是 v2，不动。

## 分叉的失效界面

两处反射绑定的是 Unity 内部实现，Unity 改内部名时不会编译失败，只会静默降级：`LogEntries.GetCountsByType` 找不到时控制台计数归零，`Material.rawRenderQueue` 找不到时回落到 `renderQueue`。判断这两处是否仍然有效，看控制台计数是否随日志增长、以及 `materials.get_properties` 对未显式设置队列的材质是否返回 `-1`，不要只看编译是否通过。

## 曾考虑的替代方案

**把 analytics 整段 `#if` 掉。** 代码更少，但 2022.3 上静默失去全部事件上报，升级时也没有对照物提示曾经存在过这段逻辑。落选原因：shim 只多一个文件，事件名、vendor key、限额与 payload 结构都保持不变，行为等价。

**为保留 asmdef 引用而给工程加 `com.unity.inputsystem` 依赖。** 能让 `Unity.InputSystem` 引用成立，但为工程没有使用的输入后端引入整包依赖，且不会改变 Active Input Handling 设置，收益与侵入性不对等。

**让 Unity 自己生成 DLL meta（导入后读回）。** 想避手写格式，但前提是包已经能在 2022.3 导入成功，而 meta 正是导入失败的原因；且默认生成的 `platformData` 会丢掉上游「Editor + 标准平台启用、Any 关闭、WSA 关闭」的意图。

**用公开的 `Material.renderQueue` 取代反射。** 编译最省事，但读取语义不同：继承时返回 shader 队列而不是 `-1`，`get_material_properties` → `set_material_properties` 的往返会静默改变材质。

**改动 `Packages/manifest.json` 直接依赖 registry 版本。** 2022.3 不满足该包的 `unity` 要求，UPM 无法解析，因此源码必须由本仓自持并改写。

## 后果

- 2022.3 上可用该包全部命令面：编辑器内调用 `CommandRegistry.DiscoverCommands()` 即可取数，命令名形如 `console status`、`runtime quit`（0.9.0-exp.1 起命令按 group 分组）。
- 工程多了 5 个程序集（`Unity.Pipeline`、`.Editor`、`.Attributes`、`.IlInterpreter`、`.CodeGen`）与 4 个 Roslyn 依赖 DLL；这些 DLL 由 meta 的 `defineConstraints` 门控，非编辑器/非 `ENABLE_RUNTIME_PIPELINE` 构建不会引入。
- vendor 副本与上游分叉：升级不再是覆盖文件，而是重放上表七处分叉；升级同时发生在 `unipackages` 仓库，本仓只跟随 `manifest.json` 的路径引用。`Documentation~/` 与 `CHANGELOG.md` 仍是 Unity 6 的说法，不作为本仓行为的权威依据。
- 引用方式把两个仓库绑在同一父目录：`file:../../unipackages/com.unity.pipeline` 要求 `nextasset` 与 `unipackages` 平级 checkout；换机器或 CI 未按此布局放置时，UPM 解析直接失败（日志里 `com.unity.pipeline` 不再出现在 `Local packages`），需要用 pack 出来的 tarball 或 registry 源替代。
- 分析事件在 2022.3 上走 legacy `...WithLimit` 通道。schema 是否在服务端注册不由本仓控制，因此事件可能在编辑器侧正常发出而服务端丢弃；这是渠道差异，不是本仓可以修的缺陷。
- 包内 `.cs.meta` 上游只带 `guid`，Unity 首次导入会扩写为完整 `MonoImporter` 块，产生一次性 git 噪声。

## 验证

包 `com.unity.pipeline` 的放置与引用（截至 2026-11-03，`-batchmode -nographics -quit`）：退出码 0，日志 `Registered 37 packages` 中该包位于 `Local packages:` 分支且指向 `/Users/andy/Workspace/github/andycai/unipackages/com.unity.pipeline`，包内 `error CS` 为 0；重新生成的 `Unity.Pipeline.csproj` 与 `NextAsset.Editor.csproj` 的 `Include` 路径全部指向新位置。

截至 2026-10-22，在工程副本（`Batchmode -nographics -quit`）上：

- 编译：5 个程序集全部产出，包内 `error CS` 与 `warning CS` 均为 0。
- 回归：EditMode 176 项（170 通过 / 0 失败 / 6 跳过）、PlayMode 10 项（10 通过 / 0 失败）。
- 插件 meta 语义：以 `PluginImporter` 逐项读回，`CodeAnalysis` 与 `CodeAnalysis.CSharp` 为 `anyPlatform=False`、`editor=True`、四个标准平台 `compatible=True`、WSA/Android `False`；`Immutable`/`Reflection.Metadata`/`CompilerServices.Unsafe` 为 `anyPlatform=True`；分析器保持 `labels=RoslynAnalyzer` 且全平台排除——与上游 v3 意图逐项一致，且 Unity 未改写这些 meta 文件。
- `defineConstraints` 语义：把其中一个 DLL 的约束临时改成未定义宏后重编译，该 DLL 从编译器的 `-r:` 引用列表中消失并导致依赖它的代码报错，证明 2022.3 执行插件级 define 约束，v2 meta 里的约束字段不是装饰。
