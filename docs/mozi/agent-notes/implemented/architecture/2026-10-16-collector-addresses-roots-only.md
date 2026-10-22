# Agent Note: 寻址只赋给收集根，依赖闭包保留完整路径寻址

Status: implemented

## 问题

收集器把每个收集组的寻址规则套用到该组依赖闭包展开后的**全部**资源上。当收集根依赖了同目录、同基名但不同扩展名的资源时（`.mat` 与 `.tif`、`.anim` 与 `.controller`、URP 包里的多个 `Lit.shader`），去扩展名寻址会让两条资源算出同一个寻址键，收集阶段直接以寻址冲突失败。

这个失败与「短寻址键」的需求直接冲突：Ported Space Shooter 样例按文件名寻址（`UIHome`、`player_ship`、`music_background`），而这些资源的依赖（`SceneArt/tile_nebula_green_dff.mat` 与 `SceneArt/tile_nebula_green_dff.tif`、`UIPanelArt/UIBgEffect.controller`）恰好同名不同扩展名。依赖资源不参与业务寻址，却因为被赋了业务寻址键而把整个收集拖失败。

同时收集器缺少「按文件名」寻址规则：默认的去扩展名相对路径规则表达不了样例里的短寻址键。

## 决策

收集器区分「收集根」与「闭包依赖」，二者使用不同的寻址口径：

- **收集根**（本组直接收集到的资源，即 `source.FindAssets` 的返回集合）套用该组配置的寻址规则。
- **闭包依赖**（依赖展开引入、但不在根集合内的资源）使用完整工程路径寻址，保留扩展名：`AddressRules.FullPathAddress`。保留扩展名是必需的——去掉扩展名后同目录同基名的资源仍会撞键。
- 收集根与依赖的写入顺序是确定的：收集根可以覆盖此前作为依赖写入的路径寻址，依赖**不得**覆盖已登记的收集根寻址；只有收集根与收集根之间的键不一致才判为寻址冲突。这样同一资源既作为某组的根、又作为另一组的依赖时，结论与组处理顺序无关。
- 新增 `EAddressRule.AddressByFileName`：取资源路径最后一段去扩展名，早于去扩展名相对路径生效，用于表达样例这类短寻址键；`AddressRules.SetFileNameAddressing` 是它的运行时载体。

## 曾考虑的替代方案

**为什么不让依赖资源不参与寻址？** 清单需要按依赖资源的寻址键解析并加载它（`AC-4`：收集范围外被依赖资源必须可按寻址键解析到），且包条目的地址表以寻址键描述包内容。没有键的依赖无法被这些既有断言表达。

**为什么依赖不用去扩展名路径寻址？** 这正是当前冲突的来源：`tile_nebula_green_dff.mat` 与 `tile_nebula_green_dff.tif` 去扩展名后同键。保留扩展名的完整路径在工程内天然唯一（AssetDatabase 路径不重复），不需要额外的去重规则。

**为什么不用显式映射文件给每个根写短名？** 显式映射需要每个项目维护一份「资源路径 → 寻址键」文件，样例这类几十条短名的项目要额外维护一份与目录结构同步的清单；而规则化寻址（按文件名 / 按目录）能从现有结构推导，成本更低。

**为什么不按「依赖也套用组规则，但冲突时自动加扩展名」处理？** 让同一个组的资源有时带扩展名、有时不带，寻址键的形态取决于依赖关系，调用方无法从规则推出键长什么样；而按根/依赖二分后，两种口径各自内部一致。

## 后果

- 好处：依赖同名不同扩展名不再导致收集失败；收集根仍可用短寻址键表达业务语义；同一资源跨组出现时的结论与处理顺序无关。
- 代价：依赖资源现在可被完整路径寻址解析，寻址键集合里同时存在短键与长路径两种形态，调用方需要按收集根规则区分。
- 代价：`AddressRules.FullPathAddress` 与 `Evaluate` 是两条独立口径，新增寻址规则时必须明确它作用于根还是依赖。
- 校验：`Assets/NextAsset/Editor/Collector/CollectorRunner.cs` 的根/依赖二分、`Assets/NextAsset/Runtime/Manifest/AddressRules.cs` 的 `FullPathAddress` 与按文件名寻址，以及既有 EditMode 用例（`AC-4` 依赖可解析、`AC-6` 同组同名不同扩展名仍判冲突）锁定两种口径。

## 验证

- `Assets/NextAsset/Tests/EditMode/BuildToolchain/CollectorTests.cs` 的 `AC4_OutOfScopeDependency_IsIncludedAndResolvable` 与 `AC6_AddressConflict_FailsWithConflictingAddress` 覆盖依赖寻址与根寻址冲突两侧。
- 样例端到端：`Assets/Samples/Space Shooter/Editor/SpaceShooterSmoke.cs` 与 `Assets/Samples/Space Shooter/Tests/PlayMode/SpaceShooterSampleTests.cs` 在收集结果上加载全部游戏寻址键。
