# Agent Note: 编辑器模拟经注册点装配，样例按程序集边界拆分

Status: implemented

## 问题

编辑器模拟必须调用收集器与 `EditorAssetEngine` 才能把工程资源当包内容加载，而这两者都只能存在于编辑器程序集：`EditorAssetEngine` 整体包在 `#if UNITY_EDITOR` 里，收集器位于 `NextAsset.Editor`。运行时程序集无法引用编辑器程序集，因此「运行时包装配代码」与「编辑器模拟装配代码」不能放在同一个程序集里。

同一处边界还带来第二个问题：样例脚本若不声明程序集，会落进 `Assembly-CSharp`，而任何 asmdef 程序集（包括测试程序集）都无法引用 `Assembly-CSharp`，于是样例的 PlayMode 测试组织不起来。

## 决策

把模拟装配拆成两侧，用显式注册点连接：

- 运行时侧 `Assets/Samples/Space Shooter/GameScript/Runtime/GameLogic/GamePackageBuilder.cs` 暴露 `EditorSimulationFactory`（`Func<string, EditorSimulationBuildResult>`）与 `TryCreateEditorSimulationPackage`；未注册时返回失败结论，不抛异常。
- 编辑器侧 `Assets/Samples/Space Shooter/Editor/SpaceShooterEditorSimulation.cs` 以 `[InitializeOnLoadMethod]` 把自己注册进该字段，并在其中运行收集器、构造模拟清单、注入寻址键到工程路径的映射。
- 样例按程序集边界拆分为 `SpaceShooter.Runtime`、`SpaceShooter.Editor`（仅编辑器）与 `SpaceShooter.PlayMode.Tests`；`Assets/Samples/Space Shooter/link.xml` 的保留规则指向 `SpaceShooter.Runtime`。

## 曾考虑的替代方案

**为什么不让运行时用反射查找编辑器装配类型？** 反射把装配失败推迟到运行期，且无法被编译期检查；注册点在两侧都有静态类型，编辑器侧装配失败会在编译期暴露。

**为什么模拟清单不直接复用收集器写出的模拟清单字节？** 收集器只产出收集结论，模拟清单由产物写出阶段生成；样例需要的是「包布局 + 依赖关系与真机构建一致，但场景条目保留工程路径」的清单，因此编辑器侧就地构造，而不是引入第二条读取路径。

**为什么不让样例脚本继续留在 `Assembly-CSharp`？** 那样测试程序集无法引用样例类型，端到端 PlayMode 验证只能重新实现一份加载逻辑，验证的不是样例本身。

**为什么不把收集器逻辑搬到运行时？** 收集器依赖 `AssetDatabase` 等编辑器 API，搬进运行时会污染运行时程序集并让玩家构建无法编译。

## 后果

- 好处：运行时程序集不出现编辑器 API；编辑器模拟的装配失败可在编译期与调用点被检出；样例类型可被测试程序集直接引用。
- 代价：`GamePackageBuilder.EditorSimulationFactory` 是一个可变静态注册点，编辑器重载程序集后由 `[InitializeOnLoadMethod]` 重新注册；玩家构建里该字段恒为空。
- 代价：样例新增三个程序集定义，资源预制体通过脚本 GUID 引用不受影响，但 `link.xml` 的保留规则必须跟随程序集名。
- 校验：`Assets/Samples/Space Shooter/Tests/PlayMode/SpaceShooterSampleTests.cs` 通过公开的 `GamePackageBuilder`、`NextAssetSystem`、`ResourcePackage` 完成加载与场景验证，编辑器侧注册失败会表现为该用例失败。
