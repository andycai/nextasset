# NextAsset

面向 Unity 的资源管理系统，覆盖「收集 → 打包 → 清单 → 下载 → 加载」完整链路，重点支持微信 / 抖音小游戏与 WebGL 平台。核心运行时零外部依赖（asmdef 无引用），按模块拆分，可独立测试。

## 特性

- **多包多模式**：`ResourcePackage` 实例持有各自的清单、缓存与调度视图，包之间不共享静态状态；运行模式分编辑器模拟（`EditorSimulation`）、离线（`Offline`）、联机（`Online`），初始化后不可切换。
- **优先级调度**：槽位制 + VIP 车道 + 优先级老化，关键操作（`CriticalPriority`）不受普通槽位排队阻塞。
- **清单体系**：二进制序列化清单，带格式版本校验、地址规则、地址冲突检查与完整性校验；支持清单解密。
- **下载系统**：调度器 + 统计 + 可替换后端（`UnityWebDownloadBackend` / `SimulatedDownloadBackend`），支持区间请求与断点观测。
- **平台桥接**：微信、抖音小游戏与 WebGL 条件编译桥接，未启用平台时回落默认实现，不引用任何平台 SDK 符号。
- **编辑器工具链**：资产收集器（规则 + 打包策略 + 依赖收集）、整批写包（默认 `ScriptableBundle`，可选内置 `AssetBundle`）、清单写入、冗余与关键预算报告、模拟清单缓存；提供收集配置、构建与构建报告三个窗口，以及可批处理的构建入口。

## 目录结构

```
Assets/NextAsset/
├── Runtime/
│   ├── Package/        # 包实例、全局注册表与驱动入口（NextAssetSystem）
│   ├── Loading/        # 句柄、Bundle 加载与缓存、AssetEngine
│   ├── AsyncOperation/ # 异步操作基类、优先级调度器（PriorityScheduler）
│   ├── Manifest/       # 清单模型、序列化、地址规则与完整性校验
│   ├── Download/       # 下载调度、任务与后端抽象
│   ├── FileAccess/     # 只读/可写文件访问抽象、沙盒与平台桥
│   ├── Platforms/      # 微信 / 抖音 / WebGL 平台桥接
│   ├── EditorBridge/   # 编辑器模拟清单供给
│   └── Utility/        # 缓冲读写、CRC32、日志、运行时设置
├── Editor/
│   ├── Build/          # 构建设置、构建管线（真机 / 编辑器模拟）、清单与报告、批处理入口
│   ├── Collector/      # 资产收集器、打包策略、寻址规则与依赖收集
│   ├── Simulate/       # 编辑器模拟清单缓存
│   ├── UI/             # Builder / Reporter 窗口
│   └── CollectorWindow.cs  # 收集配置窗口
└── Tests/
    ├── Editor/         # Foundation / Manifest / Loading / Download / FileAccess / Platforms / BuildToolchain
    ├── Runtime/        # Download / Loading
    └── Fixtures/       # 用例共享的资产夹具
```

## 环境要求

- Unity 2022.3 LTS（本项目使用 2022.3.60f1）
- Universal Render Pipeline 14.0.x
- com.unity.test-framework 1.1.33（运行测试）

## 快速开始

1. 用 Unity Hub 打开本仓库（首次打开会生成 `Library/`，耗时较长）。
2. 运行时用 `PackageBootstrapOperation` 一站式初始化（联机走「版本 → 包哈希 → 清单 → 建包」，离线读内置清单，编辑器模拟用调用方给的清单字节），拿到 `ResourcePackage`。
   加载推进是自动的：框架自带每帧驱动，宿主**不需要**调 `NextAssetSystem.Tick`；要自己控节拍时调一次 `ManualTick()` 接管。
3. 所有加载入口接受寻址键、目标类型与优先级，返回句柄（`AssetHandle` / `SceneHandle` / `SubAssetsHandle` / `AllAssetsHandle`）；用完释放句柄。

### 示例：初始化并加载一个资源

不需要挂驱动器：自动驱动已经每帧推进各包。宿主只负责建包、取句柄与收尾。

```csharp
using NextAsset.Loading;
using UnityEngine;

public sealed class NextAssetLifecycle : MonoBehaviour
{
    private void OnDestroy()
    {
        NextAssetSystem.DestroyAll();
    }
}
```

初始化包（传入编辑器工具链产出的清单字节，操作完成后通过 `Package` 取包实例）：

```csharp
using System.Threading.Tasks;
using NextAsset.AsyncOperation;
using NextAsset.Loading;
using NextAsset.Platforms;
using NextAsset.Utility;
using UnityEngine;

public static class GameBootstrap
{
    public static async Task InitAsync(byte[] manifestBytes)
    {
        // 联机模式：平台桥接由条件编译自动选择，非平台运行时回落沙盒来源。
        var init = new PackageInitializeOperation(
            "core", EPackageMode.Online, manifestBytes,
            PlatformBridgeSelector.Select(), decryptor: null);
        AsyncOperationSystem.Submit(init, "init:core");
        await init;

        ResourcePackage core = init.Package;
        AssetHandle handle = core.LoadAssetAsync("ui/button", null, NextAssetSettings.NormalPriority);

        // 句柄不是 AsyncOperationBase：用 IsDone 轮询（推进由自动驱动负责，不需要宿主调 Tick）。
        while (!handle.IsDone)
        {
            await Task.Yield();
        }

        if (handle.IsFailed)
        {
            Debug.LogError(handle.Error);
            return;
        }

        if (handle.TryGetAsset(out Object asset))
        {
            handle.Instantiate();
        }

        handle.Release();
    }
}
```

其他加载入口：

```csharp
SubAssetsHandle atlas = core.LoadSubAssetsAsync("ui/atlas", null, 0);
AllAssetsHandle all = core.LoadAllAssetsAsync("ui/icons", 0);
SceneHandle scene = core.LoadSceneAsync("scenes/main", LoadSceneMode.Additive, allowActivation: false, 1000);
// 场景延迟激活：就绪后由调用方决定何时进入
scene.AllowActivation();
```

### 示例：编辑器模拟（不打包直接加载）

编辑器内跳过打包，直接按工程资产加载（引擎选择 `EditorAssetEngine`，不产生也不读取包体文件）：

```csharp
var package = new ResourcePackage("core", EPackageMode.EditorSimulation,
    manifest, readOnly: null, writable: null, engine: null, settings: LoadingSettings.Default);
```

### 示例：联机清单更新

```csharp
using NextAsset.AsyncOperation;
using NextAsset.Download;

var service = new RemoteService("https://cdn.example.com", "core");
var backend = new UnityWebDownloadBackend();
var update = new UpdateManifestOperation(service, "1.2.3", backend, writable);
AsyncOperationSystem.Submit(update, "update-manifest:core");
await update;
// 校验通过后清单已落地到可写来源（UpdateManifestOperation.ManifestFilePath），
// 再用其字节走 PackageInitializeOperation 初始化包。
```

## 编辑器工具链

菜单 `NextAsset/` 下有三个窗口：

| 窗口 | 用途 |
|---|---|
| Collector Window | 创建/选择收集配置，增删与排序收集组，编辑打包策略、寻址规则、忽略规则与标签；执行收集预览并保存资产 |
| Builder Window | 选择构建设置与构建管线（`ScriptableBundle` 默认 / `AssetBundle` / `EditorSimulate`），执行构建/收集预览/清理，查看阶段耗时与产物路径 |
| Reporter Window | 载入 `<包名>_<版本>.report`，按概览、资源包、资源、冗余四个视图复核构建结论 |

构建设置是 `BuildSettings` 资产（`Create > NextAsset > Build Settings`），记录收集配置、包名与版本、包备注、包体命名样式、输出目录、管线、压缩方式与首包拷贝开关。

输出目录按 YooAsset 的分层组织：`Bundles/<平台>/<包名>/OutputCache` 放引擎中间产物（增量构建复用），`Bundles/<平台>/<包名>/<版本>` 放交付产物。交付目录里的文件名都以包名为前缀：

| 文件 | 说明 |
|---|---|
| `<包名>_<版本>.bytes` | 清单二进制（CRC32 尾部校验） |
| `<包名>_<版本>.json` | 同一份清单的可读 JSON，字段与二进制一致（YooAsset 同样输出该文件供预览） |
| `<包名>_<版本>.hash` | 清单二进制的 CRC32，供远端版本校验 |
| `<包名>.version` | 当前有效版本号 |
| `<包名>_<版本>.report` | 构建报告（JSON 内容） |
| `<包名>_<版本>.redundancy.txt` / `.critical-budget.txt` | 冗余与关键资源体积报告 |
| `<包名>_<版本>.simulate.bytes` | 编辑器模拟清单 |

逐包哈希只存在清单的包条目里（`FileHash` 内容 MD5 与 `FileCrc` CRC32），不再单独写 `.hash` 文件。包体文件名由命名样式决定：`BundleName`（包名）、`BundleName_HashName`（包名 + 内容哈希）、`HashName`（只用内容哈希）。勾选「拷贝到内置目录」时，清单、包哈希、版本记录、构建报告与全部包体会拍平复制到 `Assets/StreamingAssets/NextAsset/<包名>`（可读 JSON 与两份报告不复制）。

批处理构建（CI 可直接调用，失败以非零退出）：

```bash
/Applications/Unity/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$(pwd)" \
  -executeMethod NextAsset.Editor.Build.BuildCommand.BuildFromSettings \
  -nextAssetConfig "Assets/Path/CollectorConfig.asset" \
  -nextAssetOutput "Bundles/CI" \
  -nextAssetPipeline ScriptableBundle \
  -logFile Logs/build.log
```

可选参数：

| 参数 | 含义 |
|---|---|
| `-nextAssetConfig` | 收集配置资产路径 |
| `-nextAssetOutput` | 包根目录（默认 `Bundles/<平台>/<包名>`） |
| `-nextAssetPackage` | 要构建的收集包名；`all` 依次构建配置里全部启用的包 |
| `-nextAssetPipeline` | `ScriptableBundle`（默认）/ `AssetBundle` / `EditorSimulate` |
| `-nextAssetNameStyle` | `BundleName` / `BundleName_HashName` / `HashName` |
| `-nextAssetCopy` | 首包拷贝五档之一 |
| `-nextAssetCopyTags` | 按标签拷贝时的标签（分号分隔） |
| `-nextAssetNoCopy` | 等价于 `-nextAssetCopy None` |

省略时读取工程内的 `BuildSettings` 资产。

## 运行测试

编辑器内：Window > General > Test Runner，分别运行 EditMode 与 PlayMode。

命令行（本机 Unity 路径按需调整）：

```bash
/Applications/Unity/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$(pwd)" \
  -runTests -testPlatform EditMode -testResults /tmp/nextasset-editmode.xml
```

PlayMode 同理，`-testPlatform PlayMode`。注意：`-runTests` 时不加 `-quit`；编译错误以非零退出并在日志中以 `error CS` 出现，需逐条 grep 日志。

## 设计约定

- 包实例不共享静态状态，包间互不干扰；全局仅 `NextAssetSystem` 作为注册表与驱动入口。
- 加载调度自带每帧驱动（编辑器挂 `EditorApplication.update`、运行态建隐藏常驻对象）；要自己控节拍用 `ManualTick()` 接管，两条路互斥（`Tick()` 在自动驱动生效时重复调用会给一次警告）。
- 平台差异收敛在 `Platforms/` 与 `FileAccess/`，其余模块不含条件编译分支。

## 协议

MIT，见 [LICENSE](LICENSE)。UPM 包在 `Assets/NextAsset/package.json` 的 `license` 字段里同样声明。
