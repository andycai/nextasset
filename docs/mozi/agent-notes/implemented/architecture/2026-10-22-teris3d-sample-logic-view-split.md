# Agent Note: teris3d 样例以纯逻辑核心加编辑器脚本生成资产

Status: implemented

## 问题

`Assets/Samples/` 下要交付一个可玩的 3D 俄罗斯方块样例。三个问题没有代码以外的答案：

- **玩法要能在没有场景、没有渲染时被判对错。** 消行、旋转态、计分这类规则一旦和 `MonoBehaviour`、`Update`、实例化绑在一起，就只能靠肉眼进 Play Mode 验证，回归没有失败信号。
- **材质、Prefab、场景属于 Unity 序列化内容。** 按项目规范这些不得手改文本，而样例又要能重复搭建与调整布局。
- **棋盘是 2D 的，画面是 3D 的。** 相机角度与窗口比例一旦固定，竖屏或超宽窗口就会裁掉棋盘，落点也难以判断。

## 决策

### 规则层不引用 UnityEngine

`Scripts/Core/` 的四个文件（`TetrominoType`、`TetrominoTable`、`TetrisBoard`、`TetrisGame`）是纯 C#，不 `using UnityEngine`。`TetrisGame` 通过 `Changed` 事件通知状态变化，由视图层订阅重绘；重力由视图层每帧传入 `Time.deltaTime` 推进。因此 28 条 EditMode 用例能跑完整局：生成、下落、旋转、锁块、消行计分、暂停、堆到顶部结束。

`TetrominoTable` 用字符画描述四个旋转态的 SRS 摆放，字符画首行对应包围盒最高一行；`TetrisBoard` 的格子存 `(int)TetrominoType + 1`，于是「占用」与「哪种骨牌」是同一个字段，视图层采样一次就够。

### 资产由 Editor 程序集的静态入口生成

`Editor/Teris3DBuild.cs`（`Teris3D.Editor` 程序集，`includePlatforms: ["Editor"]`）的 `Teris3DBuild.All()` 负责材质、方块 Prefab 与 `Scenes/Teris3D.unity`，经 `unity command script run --entry Teris3DBuild.All` 调用。材质与 Prefab 就地更新；场景每次整体重建，所以对象 fileID 会重排，重跑只应发生在布局改动之后。

生成器必须位于 `Assets/` 内并归属一个 Editor 程序集：放在 `Assets/` 外的 `AgentScripts/` 时不进任何 csproj，C# LSP 会把每个项目类型引用报成 `CS0246`，样本文件长期处于「看起来编译失败」的状态。

### 相机按窗口比例取景，落点靠格子与提示

`Teris3DCameraFramer` 在 `Awake` 与 `LateUpdate`（窗口尺寸或 `Camera.aspect` 变化时）逐角求解相机距离：把棋盘四角变换到相机空间，按横向与纵向视锥分别算所需距离取最大。俯视角固定在一个小角度以露出方块顶面。

背墙上有按格生成的细线网格（`Well/Grid`），当前骨牌的落点用当前颜色的半透明副本绘制（`MaterialPropertyBlock` 覆写 `_BaseColor` 的 alpha，不复制材质）。两者合起来解决「3D 里看不出落哪一列」。

## 曾考虑的替代方案

**把规则写在 `MonoBehaviour` 里，靠 PlayMode 用例覆盖。** 落选：PlayMode 每条用例要等场景加载与若干帧，覆盖一整局（尤其堆到游戏结束）成本过高，且失败信息停在「某个时刻画面不对」，而不是「消两行该得 300 分」。

**用纯 3D 玩法（真实三维堆叠、六向旋转）。** 落选：那不是俄罗斯方块的规则，玩家预期与手感都不同；样例要展示的是「2D 规则 + 3D 呈现」。

**手搓场景与材质、把生成器留在 `Assets/` 外的 `AgentScripts/`。** 落选：手改 `.unity`/`.mat` 违反项目操作规范；生成器留在外部则长期被 LSP 报错污染，且下次升级 Unity 重新生成 csproj 前后状态不一致。

**落点提示用一张白色半透明材质。** 落选（已实测）：白色半透明压在深色背墙上看起来像一块已锁定的灰砖，与真实方块混淆；改为按当前骨牌色相着色。

## 后果

- 规则层可以脱离场景回归，代价是视图层必须自己搬运 `Time.deltaTime` 与输入，`Teris3DGame` 因此不持有任何规则实现。
- 生成器把「样例怎么搭」变成可读代码，代价是重跑会重写整个场景文件（fileID 变化），评审场景 diff 时必须先确认是否只重排了 fileID。
- 相机取景每帧只做一次尺寸比较，窗口不变时不重算；但取景逻辑与棋盘尺寸（10×20）通过 `Teris3DCameraFramer` 的序列化字段耦合，改棋盘规格要同步这两个数值。
- `Scenes/Teris3D.unity` 登记进 `ProjectSettings/EditorBuildSettings.asset`：PlayMode 用例按场景名加载，不进构建设置就无法加载；代价是打进构建的样例场景多了一个。

## 验证

- 规则层：`unity command test run --mode editor --filter_type assembly --filter Teris3D.EditMode.Tests`，28/28 通过（截至 2026-10-22）。
- 场景层：`unity command test run --mode playmode --filter_type assembly --filter Teris3D.PlayMode.Tests --async_tests true`，5/5 通过（截至 2026-10-22）；用例核对「渲染实例数 = 棋盘占用 + 当前骨牌 + 落点提示」。
- 实跑：编辑器 Play Mode 截图确认网格、七色方块、落点提示、HUD 与帮助行显示正常；硬降三块后 `Score=70`、可见方块数 20 与棋盘一致。
