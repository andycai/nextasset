# Agent Note: 移除原生文件（raw file）交付能力

Status: implemented

## 问题

非 AssetBundle 文件（热更 dll、配置表）一度被当作清单里的第二类条目交付：`RawFileEntry` 与包数组并列，构建期按字节原样拷进交付目录，运行期用 `ResourcePackage.TryReadRawFile` 读。

第二张表把成本摊到每一条通用能力上：

- **下载链拿不到它**。`DownloadPlan.ForTags`、`DownloaderOperation.FromTags/FromAssetAddresses`、`TotalSize`、`GetDownloadSize`、`RemainingBytesOf`、`CountSkippable` 全部只遍历 `Manifest.Bundles`；`RawFileEntry` 没有 tags 字段，也没有远端地址派生规则。于是联机模式下这些文件根本没有下发路径——「下载与读取共用同一份事实」只兑现了读取那一半。
- **平台抽象没覆盖它**。包体字节有单一供给口 `IBundlePayloadProvider`，WebGL 与小游戏靠它走 UnityWebRequest；原生文件走的是 `BuiltinFileAccess` 的 `System.IO`，而这两类平台的内置目录是 URL，读不到。
- **清缓存会误删**。`ClearCacheOperation.DeleteStaleFiles` 依据 `IsFileNameInUse` 判断文件在用，后者只查包数组。
- **加密、校验、可读 JSON 清单**各自又要接一次，而它们本来都只认包体。

同一件事还有一条便宜得多的路：产物按 `.bytes` 暂存后由 Unity 导入成 `TextAsset`，随普通包体一起打包。压缩、加密、下载计划、断点续传、清缓存白名单与平台适配全部复用，一分额外基础设施都不用。

## 决策

NextAsset 不再有「原生文件」这个概念。清单只有资源数组与包数组两张表，`ResourcePackage` 只有包体读路径，收集侧只有三种打包策略（`WholeFolder` / `PerAsset` / `MergeByTopLevelFolder`）。

**非 AssetBundle 文件由打包粒度与暂存命名解决，不由新交付类型解决。** 需要「改一个文件只下一次」就把收集组的 `PackStrategy` 设成 `PerAsset`——一个资源一个包，下载单元与文件一一对应。需要不经 Unity 导入的文件，在暂存阶段加 `.bytes` 后缀，它就成为 TextAsset。

> 取代：末尾字段这一段已由 [本地包体按路径加载](../../architecture/2026-12-08-local-bundles-load-by-path.md)
> 同批的清单格式决策取代（格式升到 5、末尾段与读取端丢弃块一起删除）；其余各段仍然有效。

**清单格式 v4 的末尾字段保留但恒为 0（已失效，见上方取代说明）。** `ManifestSerializer` 仍写出原生文件计数位，`ManifestDeserializer` 在 `formatVersion >= 4` 时整段读出后丢弃。保留的理由是让历史产物照常加载——老清单里可能真有条目，那些条目已没有任何读路径，丢弃而不是判定格式错误。格式版本号不升：布局未变，写端只是把内容恒写空。

**旧配置由收集期显式拒绝，不静默降级。** 已保存的收集组可能还带着 `PackStrategy` 值 3（曾是 `RawFile`）。`CollectorRunner` 用 `Enum.IsDefined` 拦下它并判 `ECollectFailure.InvalidGroup`，错误信息给出改法。静默降级会把它当成 `WholeFolder`，把非 AssetBundle 文件当普通资源悄悄打进 AssetBundle。

## 曾考虑的替代方案

**补齐原生文件的三块缺口（下载、解密、异步读）。** 落选：要把第二张表接进每一条通用路径，估算 250–350 行加测试，且仍然维持「同一类交付物两套基础设施」这个结构。它解决的问题正是「这张表不该单独存在」造成的，补完只是把成本固化。

**按 YooAsset 的形态改造：删掉 `RawFileEntry` 这张表，把 raw 变成 `BundleEntry` 的一个 `Kind` 取值。** 落选的理由与工作量无关，与本项目的实际需求有关。YooAsset 保留 raw 是因为它的包类型是**清单级单个枚举**（`BuildBundleType`），值域里没有「混装」，所以「我只想交付一堆非 Unity 文件」必须有一个出口；而且它的 raw 与 bundle 共用同一个 `PackageBundle` 表，边际成本接近零。本项目已经证明不需要那个出口：全部热更产物都是 `.bytes`，没有一个文件不能改名。合并进包表是「保留」路线里最便宜的一档（约净持平 155 行），在零额外收益的前提下仍是为假设中的需求付费——重新引入的条件写在「后果」里。

**继续用 `TryReadRawFile` 直读、但禁止它在联机包出现。** 落选：它把「这条路径只支持离线」变成一条构建期断言，却保留了整张表和全部读路径。既然交付侧已有等价做法，直接删除比加约束更诚实。

## 后果

**收益。** 删掉约 240 行源码、317 行测试与三处文档描述；清单、下载、校验、清缓存、加密与平台适配各少一条分支。`next` 仓的 `NextAssetBackend.ReadRawFileAsync` 改为按 `TextAsset` 取字节，与 `YooAssetRawFileSource` 同形——两个后端对同一地址的语义一致，业务侧零改动。

**代价。** 热更 dll 这类文件从此必须先改名成 `.bytes` 才能进包；「文件不进 Assets 目录」这个场景仍不支持（收集器走 `AssetDatabase` 语义，工程外文件本来就收不进来）。`TextAsset.bytes` 每次访问返回副本，2MB 级 dll 的峰值多一份，可忽略。

**验证。** `Assets/NextAsset/Tests/Editor/Manifest/ManifestRoundTripTests.cs` 的 `V4_LegacyRawSection_IsReadAndDropped` 钉住兼容边界：撤销读取端的丢弃块，该用例与另外 12 条清单往返用例一起变红。`CollectorTests.RemovedRawFileStrategy_FailsWithActionableMessage` 钉住迁移守卫。截至 2026-11-04：EditMode 299 例，293 通过、0 失败、6 跳过（既有的人工验收跳过）。

**重新引入的条件。** 两个都必须成立，缺一不算：出现**不能改名**的产物来源（工程外生成、CI 直投且不允许暂存改名），且该产物必须支持联机热更。届时按 YooAsset 的形态做——并入包表成为 `BundleEntry` 的一个类型取值，与包体共用下载计划、校验与平台供给口，不新建第二张表。
