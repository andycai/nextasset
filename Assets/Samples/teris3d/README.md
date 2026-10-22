# teris3d

3D 渲染的俄罗斯方块样例：玩法规则（棋盘、旋转态、消行、计分）在 `Scripts/Core/` 里是不引用
UnityEngine 的纯 C#，`Scripts/View/Teris3DGame.cs` 只负责输入映射、方块实例与 HUD。

## 打开方式

用 Unity 打开 `Scenes/Teris3D.unity` 并进入 Play Mode。场景已在 Build Settings 中登记。

## 操作

| 操作 | 按键 |
| --- | --- |
| 左右移动 | ← / A / D |
| 软降 | ↓ / S |
| 顺时针旋转 | ↑ / W / X |
| 逆时针旋转 | Z |
| 硬降 | 空格 |
| 暂停 | P |
| 重开 | R |

## 结构

- `Scripts/Core/TetrominoTable.cs`：七种骨牌的四个旋转态（SRS 摆放）。
- `Scripts/Core/TetrisBoard.cs`：占位判定、锁块、满行消除与下落。
- `Scripts/Core/TetrisGame.cs`：重力、7-bag 随机器、移动/旋转/硬降、计分与状态机。
- `Scripts/View/Teris3DGame.cs`：把逻辑状态映射成方块与 HUD，处理键盘输入。
- `Scripts/View/Teris3DCameraFramer.cs`：按窗口比例自动取景，保证棋盘始终完整可见。
- `Art/`、`Scenes/`：由 `Editor/Teris3DBuild.cs` 生成（材质、方块 Prefab、场景）。

## 测试

- `Tests/EditMode`：规则层，28 条用例，覆盖形状、棋盘、消行计分、暂停与结束。
- `Tests/PlayMode`：场景级，5 条用例，覆盖自启动、渲染与棋盘一致、重力、暂停提示与重开。

```bash
unity command test run --mode editor   --filter_type assembly --filter Teris3D.EditMode.Tests
unity command test run --mode playmode --filter_type assembly --filter Teris3D.PlayMode.Tests --async_tests true
```

## 重新生成资产

材质、Prefab 与场景由脚本生成。材质就地更新，场景会整体重建（对象 fileID 每次重写都会变化），
所以只在改了布局之后重跑，且需先退出 Play Mode：

```bash
unity command script run --file Assets/Samples/teris3d/Editor/Teris3DBuild.cs --entry Teris3DBuild.All
```
