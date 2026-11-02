# 收集与构建

编辑器程序集（`NextAsset.Editor`）依赖运行时，反向不成立。所有入口是编辑器代码，不要从运行时程序集里调。

## 两个资产

| 资产 | 创建 | 作用 |
|---|---|---|
| `CollectorConfig` | `Create > NextAsset > Collector Config` | 声明收集包、收集组、打包策略、寻址规则、标签 |
| `BuildSettings` | `Create > NextAsset > Build Settings` | 指定收集配置 + 包名/版本 + 输出 + 管线 + 压缩 + 首包拷贝 + 加密器 |

`BuildSettings` 默认位置是 `Assets/NextAssetBuildSettings.asset`（`BuildSettingsUtility.DefaultAssetPath`），`BuildSettingsUtility.Find()` 按它找。不要在设置资产里写本机绝对路径：输出目录留空时按当前平台与包名计算。

## 收集配置结构

`CollectorConfig` → `CollectorPackage`（包名同时是构建与运行期包名）→ `CollectGroup`：

| 字段 | 取值 | 说明 |
|---|---|---|
| `CollectPath` | 目录或通配 | 收集根；通配取首个通配符前的目录前缀 |
| `PackStrategy` | `WholeFolder` / `PerAsset` / `MergeByTopLevelFolder` / `RawFile` | `RawFile` 不进 AssetBundle，按地址登记进原生文件表，运行时用 `TryReadRawFile` 读 |
| `AddressRule` | `PathWithoutExtension` / `PrefixRewrite` / `ExplicitMapping` / `AddressByFileName` | 决定运行时寻址键 |
| `AddressPrefix` / `MappingFilePath` | | 仅对应寻址规则需要；映射文件缺失直接判 `MissingMappingFile`，不回退半份映射 |
| `IgnorePatterns` / `Tags` | | 标签会沿依赖传到被依赖包，供「按标签拷贝首包」命中 |

收集只产出结论（`CollectResult`），不写盘。`CollectorRunner.Run(config, context, packageName)` 不传包名时用首个收集包。

## 三个窗口

菜单 `NextAsset/`：

| 窗口 | 用途 |
|---|---|
| `Collector Window` | 增删/排序收集组、编辑策略与规则、收集预览 |
| `Builder Window` | 选设置与管线（`AssetBundle` / `EditorSimulate`）、构建/预览/清理、看阶段耗时与产物路径 |
| `Reporter Window` | 载入 `<包名>_<版本>.report`，按概览/资源包/资源/冗余复核 |

## 代码内构建

```csharp
BuildParameters parameters = settings.CreateParameters();   // 从资产取默认值
parameters.Config = config;
parameters.PackageName = "core";
BuildResult result = BuildRunner.Run(parameters, settings.PipelineName, progress: null);
// result.Success / ErrorMessage / Stages / Bundles / ManifestPath / OutputDirectory
List<string> removed = BuildRunner.Clean(parameters);
```

`BuildTarget.NoTarget` 表示用当前激活平台。`BuildParameters` 上还有 `CleanOutput`、`ClearBuildCache`、`VerifyBuildResult`、`EnableAssetPathValidation`、`PackSharedAssetsAlone`、`SimulateCacheDirectory`、`BundleEncryptor` / `ManifestEncryptor`（按名字从项目里的加密器实现解析）。

## 命令行构建

```bash
/Applications/Unity/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$(pwd)" \
  -executeMethod NextAsset.Editor.Build.BuildCommand.BuildFromSettings \
  -nextAssetConfig "Assets/Path/CollectorConfig.asset" \
  -nextAssetOutput "Bundles/CI" \
  -nextAssetPipeline AssetBundle \
  -logFile Logs/build.log
```

| 参数 | 含义 |
|---|---|
| `-nextAssetConfig` | 收集配置资产路径（没有 `BuildSettings` 资产时必需） |
| `-nextAssetPackage` | 包名，`all` 依次构建全部启用的包 |
| `-nextAssetOutput` | 包根目录，默认 `Bundles/<平台>/<包名>` |
| `-nextAssetPipeline` | `AssetBundle` 或 `EditorSimulate` |
| `-nextAssetNameStyle` | `BundleName` / `BundleName_HashName` / `HashName` |
| `-nextAssetCopy` | `None` / `ClearAndCopyAll` / `ClearAndCopyByTags` / `OnlyCopyAll` / `OnlyCopyByTags` |
| `-nextAssetCopyTags` | 按标签拷贝时的标签，分号分隔 |
| `-nextAssetNoCopy` | 等价 `-nextAssetCopy None` |

失败以非零退出，但**退出码不是判据**：编译错误在日志里以 `error CS` 出现，逐条 grep。

## 产物

`Bundles/<平台>/<包名>/OutputCache` 放引擎中间产物（增量复用），`<版本>` 放交付产物：

| 文件 | 说明 |
|---|---|
| `<包名>_<版本>.bytes` | 清单二进制（尾部 CRC32 校验） |
| `<包名>_<版本>.json` | 同一份清单的可读 JSON |
| `<包名>_<版本>.hash` | 清单二进制 CRC32，供远端版本校验 |
| `<包名>.version` | 当前有效版本号 |
| `<包名>_<版本>.report` | 构建报告（JSON） |
| `<包名>_<版本>.redundancy.txt` / `.critical-budget.txt` | 冗余与关键体积报告 |
| `<包名>_<版本>.simulate.bytes` | 编辑器模拟清单 |

逐包哈希只在清单的包条目里（`FileHash` 内容 MD5、`FileCrc` CRC32），不再另写 `.hash`。包体文件名由命名样式决定，运行期用同一套 `BundleFileNaming` 派生——不要手写文件名。

首包拷贝（`CopyToStreamingAssets`）把清单、包哈希、版本记录、构建报告与全部包体拍平复制到 `Assets/StreamingAssets/NextAsset/<包名>`；可读 JSON 与两份报告不复制。

## 编辑器模拟

不打包直接按工程资产加载：收集 → `ManifestWriter.BuildEditorSimulationManifest(collect, 包名, 版本)` → `EditorAssetEngine`（用 `collect.AddressByPath` 反查建地址→路径表）→ `NextAssetSystem.CreatePackage(..., EPackageMode.EditorSimulation, manifest, null, null, engine, LoadingSettings.Default)`。样例见 `Assets/Samples/Space Shooter/Editor/SpaceShooterEditorSimulation.cs`。

需要跨会话复用时可套 `SimulateManifestCache.GetOrBuild(缓存目录, 包名, 资产路径, 时间戳提供者, 构建委托, out rebuilt, out elapsed)`：时间戳全未变就复用 `Library/NextAsset/SimulateManifest` 下的缓存。

## 安全边界

- 清理发生在收集成功之后；收集失败必须保留上一次输出。
- 写入/删除只允许工程内 `Bundles/` 子目录、`Assets/StreamingAssets/NextAsset/<包名>` 与模拟缓存子路径，且拒绝含符号链接的祖先或目标树。自定义输出越界会被 `BuildPaths.IsSafeToClean` / `RequireManagedPath` 拒绝——这是设计行为，别去放宽它。
- 包名与版本必须是安全单段名。
