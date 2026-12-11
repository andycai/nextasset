# Agent Note: 同步加载与查询门面补齐，收集器加两类规则

Status: implemented

## 问题

对照 YooAsset 3.0.7 的差距清单（`.mozi/reports/2026-12-11-yooasset3-parity.md`）里，三项都落在「外部调用方看得见的形状」上：没有同步加载入口（首屏 UI 只能等帧）、没有只读查询门面（调用方得自己翻清单）、收集组只能靠一个布尔开关（条件启用与按类型过滤要改框架代码）。

## 决策

- 同步加载做成**可选能力接口** `ISyncAssetEngine`，不往 `IAssetEngine` 上堆方法：`UnityAssetEngine` 实现它（`LoadFromMemory` / `LoadFromFile` / `LoadAsset`），`EditorAssetEngine` 委托已有实现，五个测试替身不受影响。`ResourcePackage` 暴露 `LoadAssetSync / LoadSubAssetsSync / LoadAllAssetsSync`，内部由 `SyncAssetProvider` 在调用栈里完成「依赖包 → 目标包 → 资源」三步，句柄返回时已终态。来源拿不到字节、引擎不支持或包正在异步加载时，句柄以明确错误结束（`TryEnsureBundleImmediately`），不挂起、不抛异常。
- 查询门面是只读结构体：`AssetInfo`（`IsValid / Address / AssetPath / AssetName / BundleName / BundleIndex`）与 `PackageDetails`（包名、版本、资源数与包体数），入口 `ResourcePackage.GetAssetInfo / IsLocationValid / GetPackageDetails`，包销毁后一律无效。
- 收集器沿用既有规则目录模式，新增 `IGroupActiveRule`（组条件启用，与 `Enabled` 是「都满足才收集」）与 `IAssetFilterRule`（在忽略模式之后逐个决定资源去留）。两者用 `CollectGroup.ActiveRuleName / AssetFilterRuleName` 接入，空串走旧路径，旧资产反序列化不破格式；规则名打错直接以 `InvalidGroup` 失败，不回落到全收集。

## 曾考虑的替代方案

**扩展 `IAssetEngine` 加同步方法**：会让每个替身与第三方引擎实现都被迫补空实现，未选。**`LoadSceneSync` / `WaitForAsyncComplete`**：包内场景的同步激活语义不明确（SceneManager 同步 API 不接 AssetBundle 路径），`WaitForAsyncComplete` 与 PriorityScheduler 的帧预算模型冲突，均未做。**按 GUID 寻址**：清单不存 GUID，要抬格式版本，未做。**内置资源解压/导入器**：现有 `WebBundlePayloadProvider` 已覆盖 WebGL 直接读取，解到沙盒只在产品明确要求「首包解压 + 增量覆盖」时才有意义，未做。

## 后果

`ISyncAssetEngine` 是新增可选接口，未实现的引擎行为不变；五个既有引擎替身零改动。同步路径复用 `BundleLoader` 与 `BundleCache` 的落盘/解密逻辑，只是把等待压到调用栈里。收集器的两条新规则只经 `CollectorRuleCatalog` 发现，空名与未知名的行为分别固定为「旧路径」与「明确失败」。
