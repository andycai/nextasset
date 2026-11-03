# 验证

判据一律是可复跑的命令加可解析的输出，不看「看起来跑过了」。

## 测试

```bash
UNITY=/Applications/Unity/Unity.app/Contents/MacOS/Unity

# EditMode（7 个测试程序集；结果 XML 才是判据）
"$UNITY" -batchmode -nographics -projectPath "$(pwd)" \
  -runTests -testPlatform EditMode \
  -testResults /tmp/nextasset-editmode.xml -logFile /tmp/nextasset-editmode.log

# PlayMode
"$UNITY" -batchmode -nographics -projectPath "$(pwd)" \
  -runTests -testPlatform PlayMode \
  -testResults /tmp/nextasset-playmode.xml -logFile /tmp/nextasset-playmode.log
```

- **不要加 `-quit`**：加了会静默空跑，测试一条都不执行。
- **判据是结果 XML**：`grep -o 'total="[0-9]*"\|passed="[0-9]*"\|failed="[0-9]*"' /tmp/nextasset-editmode.xml | head`，`failed` 必须为 0 且 `total` 不为 0。退出码不反映失败。
- 编译错误在日志里以 `error CS` 出现，逐条 grep 而不是只看退出码。
- 测试程序集：`Foundation` / `Manifest` / `Loading` / `Download` / `FileAccess` / `Platforms` / `BuildToolchain`（EditMode）；`Download` / `Loading` / `Loading.RealEngine`（PlayMode）。

## 端到端冒烟

编辑器模拟包 + 全地址加载，一条命令拿到 `failures=N`（失败时非零退出）：

```bash
"$UNITY" -batchmode -nographics -projectPath "$(pwd)" \
  -executeMethod SpaceShooter.Editor.SpaceShooterSmoke.Run \
  -logFile /tmp/smoke.log
```

报告写在 `Logs/`（见 `SpaceShooterSmoke.WriteReport`），日志里搜 `[SpaceShooterSmoke] failures=`。同类入口：`SpaceShooter.Editor.SpaceShooterEditorSimulation`。

## 平台桥接编译

平台桥接整体包在条件编译里，编辑器与测试都不编译它们，所以单独有门禁：

```bash
Tools/ci/check_platform_compile.sh
```

## 行数门禁

```bash
python3 Tools/ci/check_line_budget.py          # Runtime 超限非零退出，Editor 超限只告警
```

## 假绿与幽灵报错的识别

| 现象 | 判定 | 做法 |
|---|---|---|
| `dotnet build` 报 0 error | 新增的 `.cs` 还没被 Unity 写进 `NextAsset.*.csproj`，等于没编译 | 先跑一次 Unity 批处理重新生成 csproj，或 `grep -c <文件名> NextAsset.Loading.Editor.Tests.csproj` 非 0 |
| LSP 报整包 `CS0246`/`CS0103`，指向 `Packages/` 里的新包 | Unity 生成的 csproj 不含后加入的包 | `grep -c com.unity.pipeline NextAsset.Editor.csproj` 为 0 即属此类误报；以批处理日志为准 |
| LSP 报 `CS0101 already contains a definition` 或同一 `using` 既「命名空间不存在」又「多余」 | 增删 C# 文件后的幽灵错误，文件已不在磁盘 | 判据改为 `dotnet build <对应>.csproj` 的 error 数与 `unity command script recompile_status`；不要为消除它改代码 |
| 测试跑满几十分钟不结束 | 测试期间改了工作树，Unity 重导入把整轮挂死 | 每轮跑完再改；挂死 `pkill -f "Unity.app/Contents/MacOS/Unity -batchmode"` 并删 `Temp/UnityLockfile` |

## 批处理里的两条限制

- **不要依赖自动驱动**：`-executeMethod` 路径里样例显式调 `package.Tick()`（`SpaceShooterSmoke` 就是这么写的），照做最稳。
- **不要写 `async/await`**：批处理没有消息泵，样例在编辑器脚本里全部用同步轮询（`Tick()` + `IsDone`）。运行时业务代码可以用 `await`，宿主有正常帧循环。
- 场景真实加载在编辑器批处理里不可用（`SceneManager.LoadSceneAsync` 仅 play mode），编辑态只验证清单里的场景路径可被 `AssetDatabase` 打开，真场景加载进 PlayMode 测试。
