# Editor/Build（NextAsset 编辑器构建）

## 术语

- **构建管线**：`IBuildPipeline` 的实现，输入 `BuildParameters`、输出 `BuildResult`；当前只有 `AssetBundleBuildPipeline` 与 `EditorSimulateBuildPipeline`，清单集中在 `BuildPipelineCatalog`，不做反射发现。
- **构建报告**：`BuildReport`，一次成功构建的 JSON 快照（`build-report.json`），供 Reporter 窗口与外部工具读取，不参与运行时行为。
- **首包拷贝**：把运行期产物复制到 `Assets/StreamingAssets/NextAsset/<包名>`，供离线模式经 `BuiltinFileAccess` 直接读取。
- **内置目录**：`BuildPaths.GetStreamingAssetsDirectory` 解析出的只读根；模拟清单**不**进这个目录。

## 概述

把收集结果翻译成可部署产物：整批写 AssetBundle、写清单/版本记录/包哈希、写冗余与关键体积报告、按开关拷贝到内置目录，并产出构建报告。编辑器窗口与批处理入口都只是这套管线的调用方。

## 使用场景

- 编辑器：`NextAsset/Builder Window` 选设置与管线后构建；`NextAsset/Reporter Window` 复核报告。
- CI：`BuildCommand.BuildFromSettings` 配合 `-nextAssetConfig` / `-nextAssetOutput` / `-nextAssetPipeline` / `-nextAssetNoCopy` 执行，失败以非零退出。
- 代码内：`BuildRunner.Run(parameters, pipelineName, progress)`；清理走 `BuildRunner.Clean`。

## 注意事项

- **收集失败必须保留上一次输出**：清空目录发生在收集成功之后，否则一次笔误就会毁掉可用的旧构建。
- **删除与拷贝有安全边界**：`BuildPaths.IsSafeToClean` 只允许工程内、非工程根、非受保护顶层目录（`Assets`/`ProjectSettings`/`Library` 等）的路径，唯一例外是 `Assets/StreamingAssets/NextAsset/<包名>`；新增写盘入口必须先过这道判定。
- **构建设置是资产而不是静态配置**：`BuildSettings` 只保存工程无关字段，输出目录留空时按当前平台与包名计算，避免把机器路径写进资产。
- **产物文件名等于包名**：不要给包体追加扩展名，也不要让包哈希文件名与包名规则分叉（见统一包产物契约）。
- **Unity 会额外写出构建清单与逐包的 manifest 文本文件**：`AssetBundlePayloadWriter` 在整批构建后清理它们；清理逻辑按包名排除，包名与输出目录同名时不会误删真实包体。
- **模拟构建不产出报告也不写包体**：它的结论路径是 `Library/NextAsset/SimulateManifest` 下的缓存文件。

## 经验教训

- 依赖闭包整包入组会同时触发三类引擎拒绝（脚本进包、资源共享、场景与资源同包）；组成规则与清单依赖下标语义见 `.mozi/knowledge/agent-notes/implemented/architecture/2026-10-19-assetbundle-composition-constraints.md`。
- 批量写入失败时 `BuildPipeline.BuildAssetBundles` 返回 `null` 而不是抛异常，只把原因写进控制台；构建侧必须把 `null` 当作失败并回传可读原因，否则会静默产出空目录。
