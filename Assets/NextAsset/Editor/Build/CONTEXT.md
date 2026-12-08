# Editor/Build（NextAsset 编辑器构建）

## 术语

- **构建管线**：`IBuildPipeline` 的实现，输入 `BuildParameters`、输出 `BuildResult`；当前有 `AssetBundle`（内置 `BuildPipeline.BuildAssetBundles`）、`ScriptableBundle`（可脚本化构建管线 `ContentPipeline`）与 `EditorSimulate` 三条，默认 `ScriptableBundle`（新建构建设置与窗口索引回落都落在它上面），`AssetBundle` 保留为对比与回退；清单集中在 `BuildPipelineCatalog`，不做反射发现。两条真机管线共用 `AssetBundleBuildPipeline` 的阶段骨架，只在构造时注入不同写出口，因此清理、交付、清单、报告与首包拷贝行为完全一致。
- **构建报告**：`BuildReport`，一次成功构建的 JSON 快照（`{包名}_{版本}.report`），供 Reporter 窗口与外部工具读取，不参与运行时行为。
- **包根目录**：`Bundles/<平台>/<包名>`；其下 `OutputCache` 放引擎中间产物，`<版本>` 放交付产物。
- **交付目录**：包根下的 `<版本>` 目录，包体、清单、可读 JSON、版本记录、包哈希与报告都在这里。
- **命名样式**：`EFileNameStyle`（`BundleName` / `BundleName_HashName` / `HashName`），决定包体在交付目录里的物理文件名，写进清单供运行期派生同一名字。
- **首包拷贝**：`EBundledCopyOption` 五档（None / 全量 / 按标签 × 是否先清空），把运行期产物复制到 `Assets/StreamingAssets/NextAsset/<包名>`，供离线模式经 `BuiltinFileAccess` 直接读取。
- **内置目录**：`BuildPaths.GetStreamingAssetsDirectory` 解析出的只读根；可读 JSON 清单、构建报告与模拟清单**不**进这个目录。
- **增量构建**：`ClearBuildCache` 关闭时不加 `ForceRebuildAssetBundle`，引擎复用 `OutputCache` 的缓存；开启时删整个包根重建。
- **依赖缓存库**：`AssetDependencyDatabase`，缓存键由资源路径、资源与 meta 的文件状态、目标平台与 Unity 版本组成；只影响收集速度，不影响结果。

## 概述

把收集结果翻译成可部署产物：整批写 AssetBundle、写清单/版本记录/包哈希、写冗余与关键体积报告、按开关拷贝到内置目录，并产出构建报告。编辑器窗口与批处理入口都只是这套管线的调用方。

## 使用场景

- 编辑器：`NextAsset/Builder Window` 选设置与管线后构建；`NextAsset/Reporter Window` 复核报告。
- CI：`BuildCommand.BuildFromSettings` 配合 `-nextAssetConfig` / `-nextAssetOutput` / `-nextAssetPackage`（含 `all`）/ `-nextAssetPipeline` / `-nextAssetNameStyle` / `-nextAssetCopy` + `-nextAssetCopyTags` / `-nextAssetNoCopy` 执行，失败以非零退出。
- 代码内：`BuildRunner.Run(parameters, pipelineName, progress)`；清理走 `BuildRunner.Clean`。

## 注意事项

- **收集失败必须保留上一次输出**：清空目录发生在收集成功之后，否则一次笔误就会毁掉可用的旧构建。
- **删除与拷贝有安全边界**：`BuildPaths.IsSafeToClean` 使用托管目录白名单，只允许工程内 `Bundles/` 子目录、`Assets/StreamingAssets/NextAsset/<包名>` 与模拟缓存子路径；祖先或目标树含符号链接时拒绝。自定义输出也必须落在这些根内，不能指向 docs 或任意临时目录。
- **构建设置是资产而不是静态配置**：`BuildSettings` 只保存工程无关字段，输出目录留空时按当前平台与包名计算，避免把机器路径写进资产。
- **包级文件名一律带包名前缀**：清单、清单 JSON、包哈希、版本记录与报告都由 `PackageFileNaming` 派生；运行期读同一份规则，不要在调用点手写文件名。
- **逐包哈希只存在清单里**：盘上只有一个包级 `.hash`（清单二进制的 CRC32）；为每个包再写一份哈希文件会与清单不同步。
- **包体先写中间目录再复制进交付目录**：引擎只能按包名落盘，交付文件名由命名样式派生。必须用复制而不是移动——把中间产物搬走会让下次构建退化成全量重建。
- **加密必须先于取哈希**：清单记录的 `FileHash`/`FileCrc` 是磁盘上那份字节（可能是密文）的，否则下载校验必然失败。
- **构建报告不随首包拷贝**：报告在管线之后由 `BuildRunner` 写出，管线内的拷贝阶段拿不到它；把它列进拷贝清单会直接抛「产物缺失」。
- **构建结果校验读引擎自报集合**：写出实现回传引擎实际产出的包名（内置构建取 `AssetBundleManifest.GetAllAssetBundles()`，SBP 取 `IBundleBuildResults.BundleInfos`），校验比对的是它与计划包集合；只比对产物列表会漏掉「引擎多补出计划外包」这一类。
- **两条真机管线共用收尾逻辑**：包体加密、MD5/CRC32 与交付命名都在 `BundleArtifactFinalizer` 里，新增写出口必须复用它，否则两条管线的清单口径会分叉。
- **Unity 会额外写出构建清单与逐包的 manifest 文本文件**：`AssetBundlePayloadWriter` 在整批构建后清理它们；清理逻辑按包名排除，包名与输出目录同名时不会误删真实包体。
- **模拟构建不产出报告也不写包体**：它的结论路径是 `Library/NextAsset/SimulateManifest` 下的缓存文件。
- **清单格式 v2 可读 v1**：v2 增加命名样式与包条目 CRC32 字段；读取 v1 时按 `BundleName` 与 0 补齐，旧产物不必重建即可读取。

## 经验教训

- 依赖闭包整包入组会同时触发三类引擎拒绝（脚本进包、资源共享、场景与资源同包）；组成规则与清单依赖下标语义见 `docs/mozi/agent-notes/implemented/architecture/2026-10-19-assetbundle-composition-constraints.md`。
- 批量写入失败时 `BuildPipeline.BuildAssetBundles` 返回 `null` 而不是抛异常，只把原因写进控制台；构建侧必须把 `null` 当作失败并回传可读原因，否则会静默产出空目录。