# 独立审查任务：nextasset-loading-runtime 切片

## 你的身份与立场

你是独立审查者。被审代码由编排代理自己编写（四次委派失败后自行实施），其自审结论**是未经验证的声明**。
不要采信作者的自评理由；按代码与证据本身判定。不预判问题、不预先豁免任何写法。

## 铁律

- **只读**：绝对不要修改任何文件、工作树或索引状态。不要 git add / commit / checkout / stash。
- 不要重跑实施者已提供证据的验证命令（下方有证据摘要）；只有**阅读代码引出具体疑虑**时才运行针对性命令。
- 不要读 .mozi/work 下的设计/计划/FRD/任务包之外的历史文档；你的输入就是本文件 + 被审代码 + 设计文档。
- 省上下文：不要反复重读同一文件；先读改为先看 diff 与关键路径。

## 工作区

`/Users/andy/Workspace/github/andycai/nextasset`（分支 main，被审代码已在此）

## 审查范围（唯一）

提交 `df2e421` 与 `c2ad488`（S5 切片），共 23 个文件：

```
Assets/NextAsset/Runtime/Loading/AllAssetsHandle.cs
Assets/NextAsset/Runtime/Loading/AssetEngine.cs
Assets/NextAsset/Runtime/Loading/AssetHandle.cs
Assets/NextAsset/Runtime/Loading/BundleCache.cs
Assets/NextAsset/Runtime/Loading/BundleLoader.cs
Assets/NextAsset/Runtime/Loading/HandleBase.cs
Assets/NextAsset/Runtime/Loading/LoadBundleOperation.cs
Assets/NextAsset/Runtime/Loading/LoadingSettings.cs
Assets/NextAsset/Runtime/Loading/ProviderBase.cs
Assets/NextAsset/Runtime/Loading/SceneHandle.cs
Assets/NextAsset/Runtime/Loading/SubAssetsHandle.cs
Assets/NextAsset/Runtime/Package/EPackageMode.cs
Assets/NextAsset/Runtime/Package/NextAssetSystem.cs
Assets/NextAsset/Runtime/Package/PackageDestroyOperation.cs
Assets/NextAsset/Runtime/Package/PackageInitializeOperation.cs
Assets/NextAsset/Runtime/Package/ResourcePackage.cs
Assets/NextAsset/Tests/EditMode/Loading/MultiPackageTests.cs
Assets/NextAsset/Tests/EditMode/Loading/PriorityPassthroughTests.cs
Assets/NextAsset/Tests/EditMode/Loading/ReferenceCountingTests.cs
Assets/NextAsset/Tests/EditMode/Loading/TestDoubles.cs
Assets/NextAsset/Tests/PlayMode/Loading/LoadingSmokeTests.cs
```

（另有两个 .asmdef 文件，内容为常规测试程序集定义，可略读。）

建议起始命令：

```bash
git show --stat df2e421 c2ad488
git diff 7b8bbfa..b247dc0 -- Assets/NextAsset/Runtime/Loading Assets/NextAsset/Runtime/Package
```

## 验收权威（设计文档）

`.mozi/work/artifacts/nextasset/2026-10-14-loading-runtime-design.md`（version 2）
其中「接口/数据/行为契约」「文件地图」「需求与验收映射」是本次验收的权威。
AC 清单在 `.mozi/work/artifacts/nextasset/2026-10-14-loading-runtime-frd.md`。

## 必须重点核查的契约（按风险排序）

1. **优先级端到端透传**：调用 Unity 原生接口时 `AssetBundleCreateRequest.priority`、`AssetBundleRequest.priority`、场景 `AsyncOperation.priority` 是否都真的写入了调用方优先级。任何写死常量（尤其 100）都是 P1。
2. **两级引用计数对称性**：句柄→提供者→包加载器；提供者引用归零要释放包加载器引用。查找任何不对称（提前回收或永不回收、重复计数、Release 幂等性被破坏）。
3. **延迟卸载时间窗语义**：默认 30 秒、0 表示立即、强制清理无视时间窗、切场景通知收紧时间窗。核查 `BundleCache.Tick` 与 `Unload` 的状态重置是否完整（例如卸载后 `ParseCount` 归零是否会掩盖重复解析）。
4. **依赖包加载**：`ResourcePackage.RequestLoadWithDependencies` 的多依赖等待、失败传播、以及它是否真的让依赖先于目标加载。注意它用了闭包捕获 `remaining`/`dependencyFailed`，检查是否存在回调时序错误。
5. **包来源装配**：`PackageInitializeOperation` 在桥接为 `UnavailablePlatformBridge` 时必须传 null，否则非平台运行时会用上能力全不可用的平台来源。核查该判定是否覆盖所有情况。
6. **线程/重入/生命周期**：静态状态（`NextAssetSystem`、`EditorAssetEngine.s_PathByKey`）、`m_Providers` 在回调中被修改时的遍历安全性、销毁包时句柄被同步 Invalidate 的路径。
7. **测试是否真的断言了行为**：特别核查 `AC15` 那条用例是否真的证明了「VIP 预留不被普通任务借用」，以及 `TestDoubles` 里 `FakeEngine` 的替身是否过于宽松而使测试失去证明力。
8. **路径边界**：确认改动全部落在设计的 `allowed_paths` 内（`Assets/NextAsset/Runtime/Loading`、`Assets/NextAsset/Runtime/Package`、`Assets/NextAsset/Tests/EditMode/Loading`、`Assets/NextAsset/Tests/PlayMode/Loading`）。

## 已知并已记录的事项（不要重复报告为 finding）

- 行数超出设计期分项目标（Loading+Package 约 2037 行 vs 目标 1500）——已知，另有专门任务处理。
- `AssetBundle.LoadFromMemoryAsync` 的跨包引用解析未在真机验证——已知残余风险 R-4。
- `EditorAssetEngine` 静态路径缓存需显式 `ResetPathCache`——已知 P3。
- 包体解密（`IBundleDecryptor`）未装配，因为当前没有实现类——已知偏差。

## 实施者提供的验证证据（不要重跑，除非阅读代码产生具体疑虑）

- 设计 v2 EditMode 命令：exit 0，Logs/loading-editmode.xml `total=15 passed=15 failed=0`。
- 设计 v2 PlayMode 命令：exit 0，Logs/loading-playmode.xml `total=4 passed=4 failed=0`。
- 全量 EditMode（main 上）：`total=143 passed=137 failed=0 skipped=6`。
- 行数门禁：`python3 Tools/ci/check_line_budget.py` exit 0（core 7170/7200、platform 795/800、total 7965/8000）。

## 输出格式（严格按此，便于编排处理）

先写「做得好的部分」（2-4 条，简短），再列 findings。每条 finding：

```
[严重度 P0|P1|P2|P3] 位置 file:line
根因：…
影响：…
证据：…（引用具体代码片段或命令输出）
建议：…
```

严重度判定：P0 = 已证实数据丢失/严重安全事件/核心功能不可用；P1 = 必须修复的正确性、安全、架构或性能问题；P2 = 有实际回归或维护风险但不阻塞交付；P3 = 不阻塞的局部改进。

最后给一行汇总：`SUMMARY: P0=n P1=n P2=n P3=n`
如果没有问题，明确写「无 finding」而不要省略。
