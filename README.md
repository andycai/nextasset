# NextAsset

面向 Unity 的资源管理系统，覆盖「收集 → 打包 → 清单 → 下载 → 加载」完整链路，重点支持微信 / 抖音小游戏与 WebGL 平台。核心运行时零外部依赖（asmdef 无引用），按模块拆分，可独立测试。

## 特性

- **多包多模式**：`ResourcePackage` 实例持有各自的清单、缓存与调度视图，包之间不共享静态状态；运行模式分编辑器模拟（`EditorSimulation`）、离线（`Offline`）、联机（`Online`），初始化后不可切换。
- **优先级调度**：槽位制 + VIP 车道 + 优先级老化，关键操作（`CriticalPriority`）不受普通槽位排队阻塞。
- **清单体系**：二进制序列化清单，带格式版本校验、地址规则、地址冲突检查与完整性校验；支持清单解密。
- **下载系统**：调度器 + 统计 + 可替换后端（`UnityWebDownloadBackend` / `SimulatedDownloadBackend`），支持区间请求与断点观测。
- **平台桥接**：微信、抖音小游戏与 WebGL 条件编译桥接，未启用平台时回落默认实现，不引用任何平台 SDK 符号。
- **编辑器工具链**：资产收集器（规则 + 打包策略 + 依赖收集）、AssetBundle 写包、清单写入、冗余与关键预算报告、模拟清单缓存。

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
│   ├── Build/          # 打包管线：写包、清单、冗余与预算报告
│   ├── Collector/      # 资产收集器与依赖收集
│   └── Simulate/       # 编辑器模拟清单缓存
└── Tests/
    ├── EditMode/       # Foundation / Manifest / Loading / Download / FileAccess / Platforms / BuildToolchain
    └── PlayMode/       # Download / Loading
```

## 环境要求

- Unity 2022.3 LTS（本项目使用 2022.3.60f1）
- Universal Render Pipeline 14.0.x
- com.unity.test-framework 1.1.33（运行测试）

## 快速开始

1. 用 Unity Hub 打开本仓库（首次打开会生成 `Library/`，耗时较长）。
2. 运行时通过 `NextAssetSystem.CreatePackage` 创建包，宿主每帧调用 `NextAssetSystem.Tick` 推进各包的加载准入、请求消费与延迟卸载。
3. 所有加载入口接受寻址键、目标类型与优先级，返回句柄（`AssetHandle` / `SceneHandle` / `SubAssetsHandle` / `AllAssetsHandle`）；用完释放句柄。

### 示例：挂载驱动并加载一个资源

把驱动入口挂到场景中常驻的 MonoBehaviour 上，每帧推进：

```csharp
using NextAsset.Loading;
using UnityEngine;

public sealed class NextAssetDriver : MonoBehaviour
{
    private void Update()
    {
        NextAssetSystem.Tick();
    }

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
        await handle;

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
    manifest, readOnly: null, writable: null, engine: null, LoadingSettings.Default);
```

### 示例：联机清单更新

```csharp
using NextAsset.Download;

var service = new RemoteService("https://cdn.example.com", "core");
var backend = new UnityWebDownloadBackend();
var update = new UpdateManifestOperation(service, "1.2.3", backend, writable);
AsyncOperationSystem.Submit(update, "update-manifest:core");
await update;
// 校验通过后清单已落地到可写来源（UpdateManifestOperation.ManifestFilePath），
// 再用其字节走 PackageInitializeOperation 初始化包。
```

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
- 加载调度由宿主驱动（`Tick`），框架不自建线程或协程心跳。
- 平台差异收敛在 `Platforms/` 与 `FileAccess/`，其余模块不含条件编译分支。
