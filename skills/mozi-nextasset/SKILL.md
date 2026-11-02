---
name: mozi-nextasset
description: 在 Unity 工程里使用 NextAsset 资源管理系统——初始化 ResourcePackage、加载资源/场景/子资源、远端版本与清单更新、包体下载、缓存清理，配置 CollectorConfig 与 BuildSettings、跑 AssetBundle 构建与批处理构建、读构建报告。用户提到 NextAsset、ResourcePackage、加载句柄（AssetHandle/SceneHandle）、资源包构建、清单（PackageManifest）、收集配置、Bundles 输出、编辑器模拟加载时使用。
disable-model-invocation: true
---

# mozi-nextasset（NextAsset 使用）

覆盖「收集 → 打包 → 清单 → 下载 → 加载」这条链路在**调用方**一侧怎么写。改动 NextAsset 自身实现不属本技能范围，走项目知识层（`docs/mozi/AGENTS.md`）。

## 先读

| 顺序 | 文件 | 为什么 |
|---|---|---|
| 1 | `README.md` | 特性、产物目录与批处理参数 |
| 2 | `Assets/NextAsset/Editor/Collector/CONTEXT.md`、`Assets/NextAsset/Editor/Build/CONTEXT.md` | 收集/构建模块的局部事实，调配置与产物前必读 |
| 3 | `Assets/Samples/Space Shooter/GameScript/Runtime/` | 唯一完整的三模式接入样例，照着抄比读源码快 |

样例的核心文件：`GamePackageBuilder.cs`（三种模式建包）、`PatchLogic/FsmNode/*`（版本 → 清单 → 下载 → 初始化流程）、`Boot.cs`（驱动）。

## 决策路由

| 你要做的事 | 读 |
|---|---|
| 在游戏里建包、加载资源、管句柄、切场景 | [references/runtime-usage.md](references/runtime-usage.md) |
| 写收集配置、产物落在哪、命令行构建、读报告 | [references/editor-build.md](references/editor-build.md) |
| 跑测试 / 批处理冒烟、判定通过、识别假绿与幽灵报错 | [references/verify.md](references/verify.md) |

## 五条不变量（违反任何一条都会静默出错）

1. **包实例不共享静态状态。** 全局只有 `NextAssetSystem` 一张注册表和一套驱动；不要在业务侧加静态缓存持有包或句柄。
2. **驱动归 `NextAssetSystem` 独占。** 自动驱动默认已挂上（编辑器 `[InitializeOnLoadMethod]`、运行时 `AfterSceneLoad`），宿主**不需要**每帧调 `Tick`。要自驱就调一次 `ManualTick()` 接管，它会拆掉自动驱动；两者混用会让同一帧推进两次。样例 `PatchManager.Update` 里那句 `NextAssetSystem.Tick()` 会与自动驱动叠加（推断：读 `NextAssetSystem` 的引导代码得出），新代码不要照抄。
3. **寻址键 ≠ 资源路径。** 运行时只认清单里的 `Address`（由收集组的 `EAddressRule` 决定），加载前先去清单里确认键存在，别把工程路径直接塞进 `LoadAssetAsync`。
4. **句柄不是异步操作。** `await handle` 或轮询 `IsDone` 都行，两者都由包级 `Tick` 唤醒，没有后台线程会来推它；释放统一走 `handle.Release()`（幂等）。
5. **模式在初始化后不可切换。** `EditorSimulation` / `Offline` / `Online` 三选一；换模式必须 `NextAssetSystem.DestroyPackage` 后重建。

## 硬约束

- 包名必须是安全单段名（无路径分隔符、无 `..`、无 Unicode 格式字符），它同时决定产物目录与远端 URL。
- 构建产物只能落在工程内 `Bundles/` 子目录、`Assets/StreamingAssets/NextAsset/<包名>` 与模拟缓存子路径；自定义输出越界会被 `BuildPaths.IsSafeToClean` 拒绝。
- 场景与普通资源必须分包（收集侧自动拆 `<包名>_scenes`），共享资源只归属一个包；手工拼 `AssetBundleBuild` 绕过收集器会被引擎整批拒绝。
- 包体解密只有 `BundleCache.TryDecryptPayload` 一处入口：构建期挂了加密器，就在 `PackageInitializeOperation` 传同一个 `IBundleDecryptor`，不要再往文件来源里挂解密。

## 最短可用路径

```csharp
using NextAsset.AsyncOperation;
using NextAsset.Loading;
using NextAsset.Platforms;

// 1. 建包（manifestBytes 来自构建产物 <包名>_<版本>.bytes）
var init = new PackageInitializeOperation(
    "core", EPackageMode.Online, manifestBytes,
    PlatformBridgeSelector.Select(), decryptor: null);
AsyncOperationSystem.Submit(init, "init:core");
await init;                                  // AsyncOperationBase 可 await
if (init.IsFailed) { Debug.LogError(init.Error); return; }

ResourcePackage package = init.Package;

// 2. 加载：地址 + 类型 + 优先级（0 常规，1000 关键，-100 后台）
AssetHandle handle = package.LoadAssetAsync("ui/button", typeof(GameObject), 0);
await handle;                                // 由包级 Tick 唤醒
if (handle.IsSucceeded && handle.TryGetAsset(out Object asset)) { /* 用 asset */ }
handle.Release();

// 3. 收尾
NextAssetSystem.DestroyPackage("core");      // 或 DestroyAll()
```

## 验证

不跑测试不算完成。最小判定：`-runTests -testPlatform EditMode` 的结果 XML 里 `failed=0` 且 `total` 不为 0（**不加** `-quit`，加了会静默空跑）。端到端行为用样例冒烟 `SpaceShooterSmoke`（编辑器模拟包 + 全地址加载）。命令与误报识别见 [references/verify.md](references/verify.md)。

本技能里的 API 签名、默认值与产物命名均由读源码与样例得到（`推断`）；命令行参数来自仓库 README、`Tools/ci/` 脚本与样例入口。写进代码前以编译结果为准。
