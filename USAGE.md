# NextAsset 使用指南

本文覆盖 `Assets/NextAsset` 的全部公开接口和典型使用方式：运行时的包、清单、加载、下载、文件访问、平台桥接，以及编辑器侧的收集、构建、报告与批处理入口。

适用版本：仓库当前工作树（截至 2026-10-25）。接口签名与行为按源码整理（推断），未在 Unity 编辑器内逐条实跑。需要可执行结论时，按第 14 章运行 EditMode / PlayMode 测试。

约定：

- 路径默认相对工程根。
- `Assets/NextAsset/Runtime` 的程序集名是 `NextAsset.Runtime`，`Assets/NextAsset/Editor` 是 `NextAsset.Editor`。
- 代码示例里的 `using` 只列示例用到的命名空间；实际工程按需补齐。
- 「包」在不同上下文有两种含义：资源包（`ResourcePackage`，运行期对象）和 AssetBundle（清单里的 `BundleEntry`，磁盘文件）。正文用「资源包」和「包体」区分。

## 目录

1. 它解决什么问题
2. 接入准备
3. 五分钟跑通
4. 核心概念
5. 运行时接口
6. 清单
7. 下载与热更新
8. 文件访问与沙盒
9. 平台桥接
10. 工具与诊断
11. 编辑器工具链
12. 端到端场景
13. 错误与排查
14. 测试与验证
附录 A 公开类型索引
附录 B 常量与默认值
附录 C 产物与目录

## 1. 它解决什么问题

NextAsset 把资源从工程资产变成可发布、可更新、可加载的运行时数据，链路是：

```text
收集（CollectorRunner）
  -> 分包（BundlePackStrategies）
  -> 打包（AssetBundleBuildPipeline / AssetBundlePayloadWriter）
  -> 清单（ManifestWriter / ManifestSerializer）
  -> 下载（RemoteVersionOperation / UpdateManifestOperation / DownloaderOperation）
  -> 加载（ResourcePackage / ProviderBase / BundleCache）
```

运行时不引用第三方包，`NextAsset.Runtime.asmdef` 的 `references` 为空。平台差异集中在 `Runtime/Platforms/` 和 `Runtime/FileAccess/`；编辑器相关分支只出现在编辑器模拟引擎、自动驱动和根目录解析里。

它不负责：

- 资源生命周期之外的业务状态管理。
- 网络协议、鉴权、CDN 规则。
- 具体加密算法。只提供 `IBundleEncryptor` / `IBundleDecryptor` / `IManifestEncryptor` / `IManifestDecryptor` 四个挂载点。
- 自动驱动游戏循环之外的心跳。框架自带自动驱动（编辑器挂 `EditorApplication.update`、运行态建隐藏常驻对象），
  宿主只在要自己控节拍时才用 `NextAssetSystem.ManualTick()` 接管。

## 2. 接入准备

### 2.1 环境

| 项 | 要求 | 依据 |
|---|---|---|
| Unity | 2022.3 LTS（仓库使用 2022.3.60f1） | `ProjectSettings/ProjectVersion.txt` |
| 渲染管线 | URP 14.0.x | 仓库自带 `Assets/Settings` |
| 测试框架 | com.unity.test-framework 1.1.33 | `Packages/manifest.json` |

### 2.2 程序集引用

- 业务代码在自带 `.asmdef` 的程序集里时，引用 `NextAsset.Runtime`。
- 编辑器脚本引用 `NextAsset.Editor`（它已经引用 `NextAsset.Runtime`）。
- 不建 `.asmdef` 的脚本走 `Assembly-CSharp`，`autoReferenced: true` 会自动看到这两个程序集。

### 2.3 目录

```text
Assets/NextAsset/
├── Runtime/
│   ├── Package/         NextAssetSystem、ResourcePackage、初始化/销毁操作
│   ├── Loading/         句柄、提供者、Bundle 加载器与缓存、AssetEngine
│   ├── AsyncOperation/  操作基类、优先级调度器、全局操作系统
│   ├── Manifest/        清单模型、二进制读写、寻址规则、命名规则
│   ├── Download/        远端地址、下载任务/调度/统计/后端
│   ├── FileAccess/      文件来源抽象、沙盒、平台桥
│   ├── Platforms/       微信 / 抖音 / WebGL 桥接
│   ├── EditorBridge/    编辑器模拟清单缓存
│   └── Utility/         缓冲读写、CRC32、日志、运行时设置
├── Editor/
│   ├── Build/           构建设置、两条构建管线、清单与报告、批处理入口
│   ├── Collector/       收集配置、规则、依赖闭包、资源来源
│   ├── Simulate/        编辑器模拟清单缓存
│   ├── UI/              Builder / Reporter 窗口
│   └── CollectorWindow.cs
└── Tests/
```

### 2.4 平台符号

`PlatformBridgeSelector` 只认这些宏：

| 宏 | 选中的桥接 |
|---|---|
| `UNITY_WECHAT_MINI_GAME` 或 `WEIXINMINIGAME`（且非 `UNITY_EDITOR`） | 微信 |
| `UNITY_DOUYIN_MINIGAME` 或 `DOUYINMINIGAME`（且非 `UNITY_EDITOR`） | 抖音 |
| `UNITY_WEBGL`（且非 `UNITY_EDITOR`） | WebGL |
| 其他 | `UnavailablePlatformBridge` |

判断顺序固定：微信、抖音先于 WebGL，因为两者是 WebGL 派生目标。

## 3. 五分钟跑通

目标：不接热更新，先用离线模式从内置目录加载一个预制体。

### 3.1 放好产物

先用编辑器构建一次（见第 11 章），把「首包拷贝」设为 `ClearAndCopyAll`，产物会写到：

```text
Assets/StreamingAssets/NextAsset/core/
├── core.version                     # 内容是一行版本号，例如 1.0.0
├── core_1.0.0.bytes                 # 清单二进制
├── core_1.0.0.json                  # 可读清单（运行期不读）
├── core_1.0.0.hash                  # 清单载荷的 CRC32（不含尾部 CRC32）
└── <包体文件>                        # 文件名由命名样式决定
```

运行期从 `FileRootResolver.ResolveBuiltinRoot("core")` 找到这个目录：编辑器下是 `Assets/StreamingAssets/NextAsset/core`，真机上是 `Application.streamingAssetsPath/NextAsset/core`。

### 3.2 驱动与初始化

```csharp
using System.Collections;
using System.Text;
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;
using NextAsset.Utility;
using UnityEngine;

public sealed class NextAssetHost : MonoBehaviour
{
    private ResourcePackage m_Package;

    private void Awake()
    {
        FileAccessSet set = FileAccessFactory.Create(EFileAccessMode.Offline, "core");
        if (!TryReadManifest(set.ReadOnly, "core", out PackageManifest manifest, out string error))
        {
            Debug.LogError("[NextAsset] " + error);
            return;
        }

        m_Package = NextAssetSystem.CreatePackage(
            "core",
            EPackageMode.Offline,
            manifest,
            set.ReadOnly,
            null,   // 离线模式没有可写来源
            null,   // engine 传 null：编辑器模拟使用 EditorAssetEngine，其余使用 UnityAssetEngine
            LoadingSettings.Default);

        StartCoroutine(LoadHome());
    }

    private void OnDestroy()
    {
        NextAssetSystem.DestroyAll();
    }

    private IEnumerator LoadHome()
    {
        AssetHandle handle = m_Package.LoadAssetAsync(
            "ui/home", typeof(GameObject), NextAssetSettings.NormalPriority);

        while (!handle.IsDone)
        {
            yield return null;
        }

        if (handle.IsFailed)
        {
            Debug.LogError("[NextAsset] 加载失败: " + handle.Error);
            yield break;
        }

        GameObject prefab = handle.Asset as GameObject;
        if (prefab != null)
        {
            Instantiate(prefab);
        }

        handle.Release();
    }

    private static bool TryReadManifest(
        IFileAccess access, string packageName, out PackageManifest manifest, out string error)
    {
        manifest = null;

        string version = "1.0.0";
        FileAccessResult<byte[]> versionRead = access.ReadAllBytes(
            PackageFileNaming.GetPackageVersionFileName(packageName));
        if (versionRead.Success && versionRead.Value != null && versionRead.Value.Length > 0)
        {
            version = Encoding.UTF8.GetString(versionRead.Value).Trim();
        }

        FileAccessResult<byte[]> read = access.ReadAllBytes(
            PackageFileNaming.GetManifestBinaryFileName(packageName, version));
        if (!read.Success)
        {
            error = "内置清单缺失: " + read.Error;
            return false;
        }

        return ManifestDeserializer.TryRead(
            read.Value, ManifestReadOptions.Default, out manifest, out error);
    }
}
```

关键点：

- 加载推进是自动的：框架自带每帧驱动，**不要**再自己调 `NextAssetSystem.Tick()`（同帧会推两次）。
  要接管节拍就调一次 `NextAssetSystem.ManualTick()`，它会拆掉自动驱动并之后由你每帧调。
- `AssetHandle` 不是 `AsyncOperationBase`，不能 `await`。用 `IsDone` 轮询，或参考第 5.7 节的协程封装。
- `handle.Release()` 只减引用，不立刻卸载包体。包体在引用归零后经过延迟卸载时间窗才回收。

### 3.3 检查清单

- [ ] 没有在自动驱动生效时又自己调 `NextAssetSystem.Tick()`（日志会给一次警告）。
- [ ] 清单版本与 `core.version` 一致。
- [ ] 清单里的包体文件名与磁盘文件一致（命名样式决定）。
- [ ] 句柄都调用了 `Release()`。
- [ ] 退出或切包时调用 `NextAssetSystem.DestroyPackage` / `DestroyAll`。

## 4. 核心概念

### 4.1 对象关系

```text
NextAssetSystem（全局注册表 + 每帧驱动）
└── ResourcePackage（一个包名一个实例，持有清单、来源、缓存、调度）
    ├── PackageManifest（资源条目 + 包条目 + 索引）
    ├── BundleCache（BundleLoader 集合 + 延迟卸载队列）
    │   └── BundleLoader（一个包体文件：引用计数、有效优先级、卸载时间点）
    ├── PriorityScheduler（本包独占的加载准入调度）
    └── ProviderBase（按寻址键共享的提供者）
        └── HandleBase（调用方持有的句柄）
```

| 概念 | 含义 |
|---|---|
| 资源包 / `ResourcePackage` | 运行期包实例。包名同时是构建产物的前缀与远端目录名。 |
| 清单 / `PackageManifest` | 寻址键到包条目、包条目到包体文件的映射。 |
| 包体 / `BundleEntry` | 一个 AssetBundle 文件的元数据：包名、内容哈希、CRC32、大小、标签。 |
| 寻址键 / address | 业务使用的字符串键，统一小写比较。 |
| 提供者 / `ProviderBase` | 同一个（寻址键、加载种类、类型）只创建一个，多个句柄共享一次加载。 |
| 句柄 / `HandleBase` | 调用方持有的结果凭证；释放时减提供者引用。 |
| 包加载器 / `BundleLoader` | 一个包体文件对应一个实例，承载提供者引用计数与优先级。 |
| 运行模式 | `EditorSimulation` / `Offline` / `Online`，初始化后不可切换。 |

### 4.2 一次加载发生了什么

```text
LoadAssetAsync(address, type, priority)
  -> 解析清单：address -> AssetEntry -> BundleEntry
  -> 创建或复用 AssetProvider
  -> RequestLoadWithDependencies：先加载依赖包体，再加载目标包体
  -> LoadBundleOperation 进入本包 PriorityScheduler 排队
  -> Tick：准入 -> 读包体字节 -> AssetBundle.LoadFromMemoryAsync -> 创建本机包
  -> 引擎加载资源 -> 提供者完成 -> 句柄 Status = Succeeded
  -> Release：句柄数归零 -> 提供者销毁 -> 包加载器引用归零 -> 延迟卸载计时
```

任何一步失败，句柄进入 `Failed`，`Error` 给出原因；不抛异常。

### 4.3 三个运行模式

| 模式 | 只读来源 | 可写来源 | 引擎 | 用途 |
|---|---|---|---|---|
| `EditorSimulation` | `EditorFileAccess`（工程根） | 沙盒 | `EditorAssetEngine` | 编辑器内跳过打包，直接按工程资产加载 |
| `Offline` | `BuiltinFileAccess`（内置根） | 无 | `UnityAssetEngine` | 首包已随应用发布，不联网 |
| `Online` | `BuiltinFileAccess`（内置根） | `SandboxFileAccess` 或 `PlatformFileAccess` | `UnityAssetEngine` | 首包 + 沙盒下载，支持热更新 |

`EditorSimulation` 的 `BundleCache` 设了 `skipPayloadRead: true`：不读取也不产生包体文件。

### 4.4 优先级

数值越大越优先。

| 常量 | 值 | 用途 |
|---|---|---|
| `NextAssetSettings.BackgroundPriority` | -100 | 后台预加载 |
| `NextAssetSettings.NormalPriority` | 0 | 常规 |
| `NextAssetSettings.CriticalPriority` | 1000 | 关键操作，进入 VIP 车道 |
| `DownloadSettings.CriticalPriority` | 1000 | 下载侧同一阈值 |

调度规则：

- 排序键是（车道、有效优先级、提交序号）。
- 有效优先级 = 基础优先级 + 老化提升。老化只作用于普通车道，且上限被钳制在 `CriticalPriority - 1`。
- VIP 车道只受总槽位约束；普通车道硬上限是 `TotalSlots - VipReservedSlots`，空闲的预留槽不外借。
- 默认 `NextAssetSettings.Default`：总槽位 8、VIP 预留 2、老化间隔 5 秒、每步 +100、上限 +900。

### 4.5 延迟卸载

- 句柄全部 `Release()` 后，提供者销毁，包加载器引用归零。
- 下一次 `Tick()` 发现引用为零时记录 `UnloadAt = now + LoadingSettings.UnloadDelaySeconds`，默认 30 秒。
- `ResourcePackage.Tick()` 到期回收。
- `ForceUnloadUnused()` 无视时间窗立即回收引用为零的包。
- `NotifySceneUnloaded()` 把时间窗收紧为零并立即回收，适合切场景后调用。

## 5. 运行时接口

### 5.1 NextAssetSystem（全局注册表与驱动）

命名空间：`NextAsset.Loading`。

| 成员 | 签名 | 说明 |
|---|---|---|
| `PackageCount` | `static int PackageCount { get; }` | 已注册资源包数量 |
| `GetPackage` | `static ResourcePackage GetPackage(string packageName)` | 按包名取包；不存在返回 `null` |
| `TryCreatePackage` | `static bool TryCreatePackage(string packageName, EPackageMode mode, PackageManifest manifest, IFileAccess readOnly, IFileAccess writable, IAssetEngine engine, LoadingSettings settings, out ResourcePackage package, out string error)` | 创建并注册；同名已存在时返回既有实例并返回 `false` |
| `CreatePackage` | `static ResourcePackage CreatePackage(...)` | 同上，不返回错误；同名已存在时返回既有实例 |
| `DestroyPackage` | `static bool DestroyPackage(string packageName)` | 销毁并注销；不存在返回 `false` |
| `DestroyAll` | `static void DestroyAll()` | 销毁全部包 |
| `Tick` | `static void Tick()` | 推进每个包的加载准入、请求消费与延迟卸载；**自动驱动已在调它**，宿主重复调会给一次警告 |

示例：

```csharp
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;
using NextAsset.Utility;
using UnityEngine;

public sealed class PackageHolder : MonoBehaviour
{
    private ResourcePackage m_Package;

    public void Initialize(PackageManifest manifest, IFileAccess readOnly)
    {
        m_Package = NextAssetSystem.CreatePackage(
            "core",
            EPackageMode.Offline,
            manifest,
            readOnly,
            null,
            null,
            LoadingSettings.Default);

        ResourcePackage same = NextAssetSystem.GetPackage("core");
    }

    private void OnDestroy()
    {
        NextAssetSystem.DestroyAll();
    }
}
```

需要区分「创建失败」和「同名已存在」时用 `TryCreatePackage`：

```csharp
using NextAsset.Loading;
using NextAsset.Utility;
using UnityEngine;

if (!NextAssetSystem.TryCreatePackage(
        "core",
        EPackageMode.Offline,
        manifest,
        readOnly,
        null,
        null,
        LoadingSettings.Default,
        out ResourcePackage package,
        out string error))
{
    // 同名已存在时 package 是既有实例；参数非法时 package 为 null。
    Debug.LogWarning(string.IsNullOrEmpty(error) ? "同名包已存在" : error);
}
```

注意：

- 同名包不会替换。要换清单，先 `DestroyPackage` 再创建。
- `Tick` 只推进包，不推进 `AsyncOperationSystem` 的调度器；两者是独立入口。
- `DestroyAll` 不重置 `AsyncOperationSystem`。

### 5.2 包的初始化与销毁

#### 5.2.1 `PackageInitializeOperation`

命名空间：`NextAsset.Loading`。它把「装配文件来源 + 解析清单 + 注册包」合成一个异步操作。

```csharp
public sealed class PackageInitializeOperation : AsyncOperationBase
{
    public PackageInitializeOperation(
        string packageName,
        EPackageMode mode,
        byte[] manifestBytes,
        IPlatformBridge platformBridge,
        IManifestDecryptor decryptor,
        LoadingSettings settings = null,
        IBundleDecryptor bundleDecryptor = null,
        IBundlePayloadProvider payloadProvider = null,
        string remoteBaseUrl = null);

    public ResourcePackage Package { get; }
}
```

`remoteBaseUrl` 只对联机模式有意义：它落在包实例上（`ResourcePackage.RemoteBaseUrl`），
下载器由它派生包体地址。不给时包仍能加载已在本地的包体，但 `CreateDownloaderFromTags` 会拒绝。

行为：

- `manifestBytes` 为空直接失败。
- 按 `mode` 调 `FileAccessFactory.Create` 装配来源。
- 清单解析走 `ManifestDeserializer.TryRead`，完整性校验开启。
- 解析成功后调用 `NextAssetSystem.CreatePackage` 注册。
- 不可用平台桥接（`UnavailablePlatformBridge`）会被替换为 `null`，避免桌面端误用平台来源。
- 当前实现不装配包体解密器：`FileAccessFactory.Create` 的 `decryptor` 参数固定传 `null`。需要包体解密时自行装配来源并直接构造 `ResourcePackage`（见 8.7）。

初始化是同步完成的：`OnStart` 里做完所有事。可以 `WaitForCompletion()`，也可以交给 `AsyncOperationSystem` 推进。

```csharp
using NextAsset.AsyncOperation;
using NextAsset.Loading;
using NextAsset.Manifest;

public static class Bootstrap
{
    public static ResourcePackage InitFromBytes(byte[] manifestBytes)
    {
        var init = new PackageInitializeOperation(
            "core",
            EPackageMode.Offline,
            manifestBytes,
            platformBridge: null,
            decryptor: null);

        if (!init.WaitForCompletion())
        {
            UnityEngine.Debug.LogError("初始化失败: " + init.Error);
            return null;
        }

        return init.Package;
    }
}
```

如果选择交给全局调度器，不要再调用 `WaitForCompletion()`：

```csharp
var init = new PackageInitializeOperation("core", EPackageMode.Offline, bytes, null, null);
AsyncOperationSystem.Submit(init, "init:core");
await init;   // 需要自动驱动或有人调用 AsyncOperationSystem.Tick
```

#### 5.2.2 三种模式的完整初始化

**离线模式**：清单在只读来源里，先读版本记录再读清单二进制。

```csharp
using System.Text;
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;

public static class OfflineBootstrap
{
    public static ResourcePackage Init(string packageName)
    {
        FileAccessSet set = FileAccessFactory.Create(EFileAccessMode.Offline, packageName);
        if (!TryReadManifestBytes(set.ReadOnly, packageName, out byte[] bytes, out string error))
        {
            UnityEngine.Debug.LogError(error);
            return null;
        }

        var init = new PackageInitializeOperation(
            packageName, EPackageMode.Offline, bytes, null, null);
        if (!init.WaitForCompletion())
        {
            UnityEngine.Debug.LogError(init.Error);
            return null;
        }

        return init.Package;
    }

    private static bool TryReadManifestBytes(
        IFileAccess access, string packageName, out byte[] bytes, out string error)
    {
        bytes = null;

        string version = "1.0.0";
        FileAccessResult<byte[]> versionRead = access.ReadAllBytes(
            PackageFileNaming.GetPackageVersionFileName(packageName));
        if (versionRead.Success && versionRead.Value != null && versionRead.Value.Length > 0)
        {
            version = Encoding.UTF8.GetString(versionRead.Value).Trim();
        }

        FileAccessResult<byte[]> read = access.ReadAllBytes(
            PackageFileNaming.GetManifestBinaryFileName(packageName, version));
        if (!read.Success)
        {
            error = "内置清单缺失: " + read.Error;
            return false;
        }

        bytes = read.Value;
        error = string.Empty;
        return true;
    }
}
```

**联机模式**：清单由 `UpdateManifestOperation` 下载并落到可写来源，再初始化。完整流程见 7.2。初始化片段：

```csharp
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;
using NextAsset.Platforms;

IPlatformBridge bridge = PlatformBridgeSelector.Select();
if (bridge is UnavailablePlatformBridge)
{
    bridge = null;
}

FileAccessSet set = FileAccessFactory.Create(EFileAccessMode.Online, packageName, bridge, null);

// version 来自 RemoteVersionOperation.Version
string manifestFileName = PackageFileNaming.GetManifestBinaryFileName(packageName, version);
FileAccessResult<byte[]> read = set.Writable.ReadAllBytes(manifestFileName);
if (!read.Success)
{
    UnityEngine.Debug.LogError(read.Error);
    return;
}

byte[] manifestBytes = read.Value;

var init = new PackageInitializeOperation(
    packageName,
    EPackageMode.Online,
    manifestBytes,
    bridge,
    decryptor: null);
init.WaitForCompletion();
```

**编辑器模拟**：清单由编辑器侧生成，资源按工程路径直读，不读包体。

```csharp
#if UNITY_EDITOR
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NextAsset.Loading;
using NextAsset.Manifest;

public static class EditorSimulationBootstrap
{
    public static ResourcePackage Init(
        CollectorConfig config, string packageName, string packageVersion)
    {
        var context = new CollectorContext
        {
            Source = new AssetDatabaseCollectorSource(BuildPaths.ProjectRoot),
        };

        CollectResult collect = CollectorRunner.Run(config, context, packageName);
        if (!collect.Success)
        {
            UnityEngine.Debug.LogError(collect.ErrorMessage);
            return null;
        }

        PackageManifest manifest = ManifestWriter.BuildEditorSimulationManifest(
            collect, packageName, packageVersion);
        byte[] bytes = ManifestSerializer.ToBytes(manifest);

        var init = new PackageInitializeOperation(
            packageName, EPackageMode.EditorSimulation, bytes, null, null);
        return init.WaitForCompletion() ? init.Package : null;
    }
}
#endif
```

自定义寻址键时，`EditorAssetEngine` 的默认路径缓存不够用，需要注入寻址键到工程路径的映射，并直接注册包：

```csharp
#if UNITY_EDITOR
using System.Collections.Generic;
using NextAsset.Loading;
using NextAsset.Manifest;

public static class EditorPackageFactory
{
    public static ResourcePackage Create(
        string packageName,
        PackageManifest manifest,
        IReadOnlyDictionary<string, string> addressToProjectPath)
    {
        var engine = new EditorAssetEngine();
        engine.SetAddressPathMap(addressToProjectPath);   // key 是寻址键，value 是 Assets/... 路径

        return NextAssetSystem.CreatePackage(
            packageName,
            EPackageMode.EditorSimulation,
            manifest,
            null,       // 编辑器模拟不读包体
            null,
            engine,
            LoadingSettings.Default);
    }
}
#endif
```

`EditorAssetEngine` 的解析顺序：

1. 注入的 `addressPathMap`（原样、再小写）。
2. 工程路径缓存：完整路径、小写完整路径、去扩展名的小写路径。

#### 5.2.3 `PackageDestroyOperation`

```csharp
public sealed class PackageDestroyOperation : AsyncOperationBase
{
    public PackageDestroyOperation(string packageName);
    public bool Destroyed { get; }   // 目标包此前是否存在
}
```

销毁会：

- 让该包全部在途句柄失败，错误为 `资源包已销毁`。
- 清空提供者表。
- 标记缓存已销毁，并强制回收全部包加载器。

不影响其他包。

```csharp
var destroy = new PackageDestroyOperation("core");
destroy.WaitForCompletion();
```

#### 5.2.4 直接构造 `ResourcePackage`

```csharp
public ResourcePackage(
    string packageName,
    EPackageMode mode,
    PackageManifest manifest,
    IFileAccess readOnly,
    IFileAccess writable,
    IAssetEngine engine,
    LoadingSettings settings,
    Func<double> timeProvider = null);
```

`engine` 为 `null` 时按模式选择默认引擎：

- `EditorSimulation` 且 `UNITY_EDITOR`：`EditorAssetEngine`。
- 其余：`UnityAssetEngine`。

直接构造不会注册到 `NextAssetSystem`，`NextAssetSystem.Tick()` 不会推进它。需要注册就用 `NextAssetSystem.CreatePackage`。`timeProvider` 主要供测试注入时间源。

#### 5.2.5 一站式初始化 `PackageBootstrapOperation`

把「版本请求 → 包哈希 → 清单下载校验落地 → 建包」串成一个操作，是三种模式共同的推荐入口。

```csharp
public sealed class PackageBootstrapOperation : AsyncOperationBase
{
    public PackageBootstrapOperation(string packageName, EPackageMode mode, BootstrapOptions options = null);

    public ResourcePackage Package { get; }
    public string Version { get; }
    public PackageManifest Manifest { get; }
    public RemoteService RemoteService { get; }
}
```

`BootstrapOptions` 只放「不同接入方真的会不同」的字段：

| 字段 | 用途 |
|---|---|
| `RemoteBaseUrl` | 联机必填；落在包实例上，下载器由它派生包体地址 |
| `EditorSimulationManifestBytes` | 编辑器模拟必填（模拟清单只能由编辑器侧产出） |
| `PlatformBridge` | 默认 `PlatformBridgeSelector.Select()` |
| `ManifestDecryptor` / `BundleDecryptor` | 两个解密挂载点，语义与 `PackageInitializeOperation` 一致 |
| `DownloadBackend` | 默认 `UnityWebDownloadBackend` |
| `LoadingSettings` | 默认 `LoadingSettings.Default` |
| `VerifyManifestHash` | 默认 `true`：先请求 `.hash` 再校验清单，防整份清单被替换 |
| `TimeProvider` | 测试注入确定性时钟 |

```csharp
var bootstrap = new PackageBootstrapOperation(
    "core", EPackageMode.Online,
    new BootstrapOptions { RemoteBaseUrl = "https://cdn.example.com/next" });

if (!bootstrap.WaitForCompletion())   // 或 AsyncOperationSystem.Submit + await
{
    UnityEngine.Debug.LogError("初始化失败: " + bootstrap.Error);
    return;
}

ResourcePackage package = bootstrap.Package;

// 包体单独下：只构造任务集合，不自动开始传输
DownloaderOperation downloader = package.CreateDownloaderFromTags(totalConcurrency: 8);
downloader.Begin();
```

三种模式的输入差异只有一格：联机给 `RemoteBaseUrl`，离线什么都不用给（读内置
`{包名}.version` 与 `{包名}_{版本}.bytes`），编辑器模拟给清单字节。缺哪一格就报哪一格，
错误信息指名该给哪个字段。

它**不下载包体**：初始化成功只表示「清单可用、包已建好」。两步分开，才能让「进不去游戏」
与「下不动补丁」在日志里是两件事。

同名包已注册时它直接失败并要求先 `DestroyPackage`：`CreatePackage` 会静默返回既有实例，
于是这次的清单被丢掉，现象是「改了资源没生效」。

### 5.3 加载入口 `ResourcePackage`

命名空间：`NextAsset.Loading`。

| 方法 | 返回 | 说明 |
|---|---|---|
| `LoadAssetAsync(string address, Type assetType, int priority)` | `AssetHandle` | 加载主资源 |
| `LoadSubAssetsAsync(string address, Type assetType, int priority)` | `SubAssetsHandle` | 加载地址对应资源的全部子资源 |
| `LoadAllAssetsAsync(string address, int priority)` | `AllAssetsHandle` | 加载该地址所属包体内的全部资源（含无独立寻址键者） |
| `LoadSceneAsync(string address, LoadSceneMode mode, bool allowActivation, int priority)` | `SceneHandle` | 按清单条目解析场景路径并加载 |

公共成员：

| 成员 | 说明 |
|---|---|
| `PackageName` / `Mode` / `Manifest` / `Cache` / `Scheduler` | 只读状态 |
| `ProviderCount` | 当前提供者数量 |
| `ForceUnloadUnused()` | 无视时间窗回收引用为零的包加载器，返回回收个数 |
| `NotifySceneUnloaded()` | 切场景通知：时间窗收紧为零并立即回收 |
| `Tick()` | 推进一帧：调度器 -> 消费请求 -> 延迟卸载 |
| `Destroy()` | 释放本包全部提供者与包加载器 |

示例：主资源

```csharp
using System.Collections;
using NextAsset.Loading;
using NextAsset.Utility;
using UnityEngine;

public sealed class AssetLoader : MonoBehaviour
{
    public IEnumerator LoadPrefab(ResourcePackage package, string address, Transform parent)
    {
        AssetHandle handle = package.LoadAssetAsync(
            address, typeof(GameObject), NextAssetSettings.NormalPriority);

        while (!handle.IsDone)
        {
            yield return null;   // 推进由自动驱动负责，宿主不必调 Tick()
        }

        if (handle.IsFailed)
        {
            Debug.LogError($"加载 {address} 失败: {handle.Error}");
            yield break;
        }

        if (handle.TryGetAsset(out Object asset))
        {
            Instantiate(asset, parent);
        }

        handle.Release();
    }
}
```

`assetType` 传 `null` 表示不限定类型，由引擎返回主资源。

示例：子资源

```csharp
SubAssetsHandle handle = package.LoadSubAssetsAsync("ui/atlas", typeof(Sprite), 0);
while (!handle.IsDone) yield return null;

if (handle.TryGetSubAssets(out Object[] sprites))
{
    foreach (Object sprite in sprites)
    {
        Debug.Log(sprite.name);
    }
}

handle.Release();
```

示例：同一寻址键的多个句柄

```csharp
AssetHandle a = package.LoadAssetAsync("ui/home", typeof(GameObject), 0);
AssetHandle b = package.LoadAssetAsync("ui/home", typeof(GameObject), 0);

// 同一个提供者：只发起一次引擎加载，b 共享 a 的结果。
// 两个句柄都要释放，提供者才销毁。
a.Release();
b.Release();
```

提供者的复用键是 `address + "|" + 加载种类 + "|" + 类型全名`。类型不同会创建两个提供者。

底层加载对象（通常由 `ResourcePackage` 创建，不需要业务直接调用）：

`BundleCache`：

| 成员 | 说明 |
|---|---|
| `BundleCache(IAssetEngine engine, IFileAccess readOnly, IFileAccess writable, LoadingSettings settings, Func<double> timeProvider = null, bool skipPayloadRead = false)` | 构造 |
| `DiskReadCount` | 读取包体字节的次数 |
| `Loaders` | 全部包加载器 |
| `GetOrCreate(string bundleName, string fileName = null)` | 取或建包加载器 |
| `Tick()` | 推进延迟卸载，返回回收个数 |
| `ForceUnloadUnused()` | 无视时间窗回收引用为零的包 |
| `OnSceneUnloaded()` | 时间窗收紧为零并立即回收 |

`BundleLoader`：

| 成员 | 说明 |
|---|---|
| `BundleLoader(string bundleName, string fileName = null)` | 构造 |
| `BundleName` / `FileName` | 逻辑包名与物理文件名 |
| `ProviderCount` | 引用它的提供者数量 |
| `IsLoaded` / `IsFailed` / `IsUnloaded` / `Error` | 状态 |
| `ParseCount` | 从来源读取并创建包体的次数 |
| `EffectivePriority` | 提供者与依赖方的最大优先级 |
| `UnloadAt` | 延迟卸载到期时间；正无穷表示未安排 |

### 5.4 句柄

命名空间：`NextAsset.Loading`。

#### 5.4.1 `HandleBase` 公共成员

| 成员 | 类型 | 说明 |
|---|---|---|
| `Address` | `string` | 寻址键 |
| `Priority` | `int` | 调用方传入的优先级 |
| `Status` | `EOperationStatus` | `Running` / `Succeeded` / `Failed` |
| `Error` | `string` | 失败原因；成功时为空 |
| `Progress` | `float` | 0 到 1 |
| `IsDone` | `bool` | 成功或失败 |
| `IsSucceeded` / `IsFailed` | `bool` | 结果判定 |
| `IsReleased` | `bool` | 是否已经释放 |
| `IsValid` | `bool` | 成功且未释放 |
| `Release()` | `void` | 幂等；重复调用不抛异常，也不重复减引用 |

失败语义：句柄失败后 `TryGet*` 返回 `false`，结果为空；不会抛异常。

#### 5.4.2 `AssetHandle`

| 成员 | 签名 | 说明 |
|---|---|---|
| `Asset` | `UnityEngine.Object Asset { get; }` | 主资源；加载中、失败或已释放时为 `null` |
| `TryGetAsset` | `bool TryGetAsset(out Object asset)` | 句柄有效且资源非空时返回 `true` |
| `Instantiate` | `Object Instantiate(Transform parent = null, bool worldPositionStays = false)` | 同步实例化；无效或不可实例化时返回 `null` |
| `InstantiateAsync` | `AsyncOperationBase InstantiateAsync(Transform parent = null, bool worldPositionStays = false)` | 异步实例化操作 |

实例化规则：

- `GameObject` / `Component` 走 `Object.Instantiate`，可指定父节点。
- 其他资源走无参 `Object.Instantiate`。
- 实例不持有包引用，句柄释放后实例仍可用。

关于 `InstantiateAsync`：它返回的是基类 `AsyncOperationBase`，具体操作类型是私有嵌套类，外部拿不到 `Result`。当前实现只适合「等完成」或「需要进调度器排队」的场景；要拿实例对象，先用 `Instantiate()`，或自行封装。这个限制属于当前接口形态，不是使用错误（推断，见 `AssetHandle.cs`）。

#### 5.4.3 `SubAssetsHandle` / `AllAssetsHandle`

| 类型 | 成员 | 说明 |
|---|---|---|
| `SubAssetsHandle` | `Object[] SubAssets`、`int Count`、`bool TryGetSubAssets(out Object[])` | 子资源集合；失败或已释放时为空数组 |
| `AllAssetsHandle` | `Object[] AllAssets`、`int Count`、`bool TryGetAllAssets(out Object[])` | 当前实现返回地址对应资源的子资源集合，与 `SubAssetsHandle` 同源 |

`AllAssetsHandle` 的 XML 注释写的是「包内全部资源」，但 `AssetProvider` 对 `ELoadKind.All` 实际调用的是 `LoadSubAssets`。按代码行为使用，不要假设它返回整个包体的全部资源。

### 5.5 场景

场景加载入口：

```csharp
SceneHandle LoadSceneAsync(string address, LoadSceneMode mode, bool allowActivation, int priority);
```

`address` 必须是清单里存在的寻址键。场景条目的 `AssetName` 是场景路径（真机清单里是包内文件名；编辑器模拟清单里保留工程路径），`SceneProvider` 用它调用 `SceneManager.LoadSceneAsync`。

| 成员 | 说明 |
|---|---|
| `Scene` | 加载成功后的 `Scene` |
| `IsActivated` | 是否已经允许激活 |
| `NativeOperation` | 本机 `UnityEngine.AsyncOperation`，用于观测优先级 |
| `TryGetScene(out Scene)` | 句柄有效且场景有效时返回 `true` |
| `AllowActivation()` | 允许延迟激活；加载完成前调用也有效 |
| `Unload()` | 卸载场景并释放句柄，句柄随即失效 |

完整示例：

```csharp
using System.Collections;
using NextAsset.Loading;
using NextAsset.Utility;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class SceneLoader : MonoBehaviour
{
    public IEnumerator LoadBattleAdditive(ResourcePackage package)
    {
        SceneHandle handle = package.LoadSceneAsync(
            "scenes/battle",
            LoadSceneMode.Additive,
            allowActivation: false,
            NextAssetSettings.CriticalPriority);

        while (!handle.IsDone)
        {
            yield return null;
        }

        if (handle.IsFailed)
        {
            Debug.LogError(handle.Error);
            yield break;
        }

        // 前置资源、UI、过场都准备好后再放行。
        handle.AllowActivation();

        if (handle.TryGetScene(out Scene scene))
        {
            SceneManager.SetActiveScene(scene);
        }
    }

    public void UnloadBattle(ResourcePackage package, SceneHandle handle)
    {
        handle.Unload();
        package.NotifySceneUnloaded();   // 立即回收引用已归零的包体
    }
}
```

注意：

- `SceneManager.LoadSceneAsync` 只在 play mode 可用。编辑器编辑态调用会失败；编辑器内验证场景清单请用 PlayMode 测试或检查清单条目。
- `Unload()` 发起卸载后句柄立即失效，不代表卸载已经完成。
- `NotifySceneUnloaded()` 只处理包体回收，不负责卸载场景。

### 5.6 设置、优先级与共享工作

#### 5.6.1 `NextAssetSettings`

命名空间：`NextAsset.Utility`。

```csharp
public NextAssetSettings(
    int totalSlots,
    int vipReservedSlots,
    int diskLoadReservedSlots,
    double agingIntervalSeconds,
    int agingBoostPerStep,
    int agingMaxBoost,
    ELogLevel logLevel);
```

| 属性 | 默认值 | 说明 |
|---|---|---|
| `TotalSlots` | 8 | 调度器总槽位 |
| `VipReservedSlots` | 2 | VIP 硬预留槽位；普通车道容量 = 总槽位 - 该值 |
| `DiskLoadReservedSlots` | 1 | 当前实现只做参数校验与保存，调度器未读取 |
| `AgingIntervalSeconds` | 5.0 | 普通车道每等待这么久提升一次 |
| `AgingBoostPerStep` | 100 | 每次提升的优先级 |
| `AgingMaxBoost` | 900 | 提升上限；有效优先级不超过 `CriticalPriority - 1` |
| `LogLevel` | `Warning` | 当前实现不自动配置日志，需要时自行传给 `NextLogger` |

构造校验：槽位为正、预留非负、`vipReservedSlots + diskLoadReservedSlots <= totalSlots`、老化参数非负且间隔为正。

#### 5.6.2 `LoadingSettings`

```csharp
public LoadingSettings(double unloadDelaySeconds, NextAssetSettings runtimeSettings = null);

public static LoadingSettings Default { get; }              // 30 秒延迟卸载
public double UnloadDelaySeconds { get; }                   // 0 表示引用归零立即卸载
public NextAssetSettings RuntimeSettings { get; }
public int VipReservedSlots { get; }                        // RuntimeSettings.VipReservedSlots
```

示例：

```csharp
using NextAsset.Loading;
using NextAsset.Utility;

var settings = new LoadingSettings(
    unloadDelaySeconds: 5.0,
    runtimeSettings: new NextAssetSettings(
        totalSlots: 16,
        vipReservedSlots: 4,
        diskLoadReservedSlots: 2,
        agingIntervalSeconds: 3.0,
        agingBoostPerStep: 50,
        agingMaxBoost: 900,
        logLevel: ELogLevel.Info));

ResourcePackage package = NextAssetSystem.CreatePackage(
    "core", EPackageMode.Online, manifest, readOnly, writable, null, settings);
```

#### 5.6.3 `PriorityScheduler`

命名空间：`NextAsset.AsyncOperation`。每个资源包有一个独立实例，也可以单独使用。

| 成员 | 说明 |
|---|---|
| `PriorityScheduler(NextAssetSettings settings, Func<double> timeProvider = null)` | 构造 |
| `Registry` | `SharedWorkRegistry`；请求者与依赖传播参与基础优先级 |
| `PendingCount` / `RunningCount` | 队列与执行中数量 |
| `RunningNormalCount` / `RunningVipCount` | 分车道执行数 |
| `Submit(AsyncOperationBase operation, string workKey = null)` | 入队 |
| `Tick()` | 先准入，再推进执行中操作并回收完成项 |
| `GetLane(AsyncOperationBase operation)` | 查询车道 |

`ELane`：`Vip = 0`、`Normal = 1`。

#### 5.6.4 `SharedWorkRegistry`

按工作键维护请求者集合与依赖方集合：

```csharp
using NextAsset.AsyncOperation;
using NextAsset.Utility;

var registry = new SharedWorkRegistry();

registry.RegisterRequester("battle-entry", requesterA, NextAssetSettings.NormalPriority);
registry.RegisterRequester("battle-entry", requesterB, 200);

registry.AddDependency("battle-scene", "battle-entry");   // 场景的优先级不低于入口资源

registry.TryGetBasePriority("battle-scene", out int priority);   // 200
registry.ReleaseRequester("battle-entry", requesterA);           // 幂等
registry.SetRequesterPriority("battle-entry", requesterB, 300);
```

基础优先级取全部请求者的最大值，再与全部依赖方（递归）的最大值合并。请求者归零且没有依赖方时登记项移除。

异常与幂等：工作键为空、请求者为空、依赖成环会抛异常；`ReleaseRequester` 对未登记的请求者是幂等的，不抛异常。

### 5.7 异步操作

命名空间：`NextAsset.AsyncOperation`。

#### 5.7.1 `EOperationStatus`

| 值 | 含义 |
|---|---|
| `NotStarted` | 未开始 |
| `Running` | 进行中 |
| `Succeeded` | 成功 |
| `Failed` | 失败 |

进入成功或失败后不可逆。

#### 5.7.2 `AsyncOperationBase`

| 成员 | 说明 |
|---|---|
| `Status` / `IsDone` / `IsSucceeded` / `IsFailed` / `Error` | 状态与错误 |
| `Progress` | 0 到 1；有子操作时取子操作平均进度 |
| `Priority` | 基础优先级，可读写 |
| `GetAwaiter()` | 语言级 `await` |
| `WaitForCompletion()` | 同步推进直到完成；失败返回 `false`，不抛异常 |
| `AddCompletionCallback(Action<AsyncOperationBase>)` | 完成时同步触发；已完成时立即触发 |
| `RemoveCompletionCallback` | 移除回调 |
| `AddChild(AsyncOperationBase child)` | 组合；全部子操作完成前父操作不得成功，任一子操作失败即失败 |

子类可覆写：

```csharp
protected virtual void OnStart();                       // 开始时一次
protected virtual void OnUpdate();                      // 每步推进
protected void SetProgress(float value);                // 0..1，越界取边界
protected void SetSucceeded();                          // 仅在 Running 且子操作全部完成时生效
protected void SetFailed(string error);                 // 仅在 Running 时生效
```

#### 5.7.3 四种消费方式

**await**（操作必须先进入某个调度器或在别处被 Start）：

```csharp
using System.Threading.Tasks;
using NextAsset.AsyncOperation;
using NextAsset.Loading;
using UnityEngine;

public static class InitDemo
{
    public static async Task RunAsync(byte[] bytes)
    {
        var init = new PackageInitializeOperation("core", EPackageMode.Offline, bytes, null, null);
        AsyncOperationSystem.Submit(init, "init:core");
        await init;

        if (init.IsFailed)
        {
            Debug.LogError(init.Error);
        }
    }
}
```

**协程**（`AsyncOperationBase` 实现了 `IEnumerator`，`yield return operation` 会等到完成）：

```csharp
using System.Collections;
using NextAsset.AsyncOperation;
using UnityEngine;

public sealed class OperationWaiter : MonoBehaviour
{
    private IEnumerator WaitOp(AsyncOperationBase operation)
    {
        yield return operation;
        Debug.Log(operation.Status);
    }
}
```

**同步等待**：

```csharp
if (!operation.WaitForCompletion())
{
    Debug.LogError(operation.Error);
}
```

只适合 `OnUpdate` 不依赖真实时间、且能在一帧内完成的操作。对网络下载或依赖每帧推进的操作会忙等。

**完成回调**：

```csharp
operation.AddCompletionCallback(op =>
{
    Debug.Log(op.IsSucceeded ? "完成" : op.Error);
});
```

#### 5.7.4 驱动方式：自动与手动互斥

| 入口 | 行为 |
|---|---|
| `AsyncOperationSystem.Settings` | 默认调度设置；必须在首次访问 `Scheduler` 前设置 |
| `AsyncOperationSystem.Scheduler` | 全局调度器（懒创建） |
| `AsyncOperationSystem.PendingCount` / `RunningCount` | 队列与执行中数量 |
| `AsyncOperationSystem.IsAutoDriveActive` | 当前是否由自动驱动 |
| `AsyncOperationSystem.EnsureAutoDrive()` | 编辑器编辑态挂 `EditorApplication.update`；运行态创建隐藏常驻 `AsyncOperationDriver` |
| `AsyncOperationSystem.ManualTick()` | 首次调用即接管：拆除自动驱动，且之后不再创建；随后推进一帧 |
| `AsyncOperationSystem.Tick()` | 只推进调度器，不改变自动/手动模式 |

自动注册点：

- 编辑器：`[InitializeOnLoadMethod]`。
- 运行期：`[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]`。

因此大多数情况下 `AsyncOperationSystem.Submit` 后 `await` 可以直接用。只要有一处调用过 `ManualTick()`，自动驱动就永久关闭，直到 `ResetForTests()`。

`AsyncOperationSystem.Settings` 必须在第一次访问 `Scheduler` 之前设置；调度器是懒创建并持有当时传入的设置。

#### 5.7.5 自定义异步操作

```csharp
using System.Threading.Tasks;
using NextAsset.AsyncOperation;
using NextAsset.Utility;
using UnityEngine;

public sealed class DelayOperation : AsyncOperationBase
{
    private readonly float m_Duration;
    private float m_Elapsed;

    public DelayOperation(float duration)
    {
        m_Duration = Mathf.Max(0.01f, duration);
        Priority = NextAssetSettings.NormalPriority;
    }

    protected override void OnUpdate()
    {
        m_Elapsed += Time.unscaledDeltaTime;
        SetProgress(m_Elapsed / m_Duration);

        if (m_Elapsed >= m_Duration)
        {
            SetSucceeded();
        }
    }
}

public static class DelayDemo
{
    public static async Task RunAsync()
    {
        var op = new DelayOperation(1f);
        AsyncOperationSystem.Submit(op, "demo:delay");
        await op;
    }
}
```

调度器会在准入时调用 `Start()`，之后每帧 `Step()`。`Step()` 先调 `OnUpdate`，再推进子操作；如果子操作失败，父操作随之失败。

### 5.8 资源引擎

命名空间：`NextAsset.Loading`。

#### 5.8.1 `IAssetEngine`

| 方法 | 说明 |
|---|---|
| `bool TryResolveLoadName(string address, string assetName, out string loadName)` | 把寻址键与清单里的 `AssetName` 解析成引擎侧加载名 |
| `IEngineRequest CreateBundle(string bundleName, byte[] data, int priority)` | 从字节创建本机包 |
| `IEngineRequest LoadAsset(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)` | 加载主资源 |
| `IEngineRequest LoadSubAssets(IEngineRequest bundleRequest, string loadName, Type assetType, int priority)` | 加载子资源 |
| `IEngineRequest LoadScene(string scenePath, LoadSceneMode mode, int priority)` | 加载场景 |
| `void UnloadScene(Scene scene)` | 卸载场景 |
| `void UnloadBundle(IEngineRequest bundleRequest)` | 释放本机包体 |

所有加载方法都必须把调用方优先级写入本机异步请求。`UnityAssetEngine` 通过 `AsyncOperation.priority` 透传。

#### 5.8.2 `IEngineRequest`

| 成员 | 说明 |
|---|---|
| `Priority { get; set; }` | 本机请求优先级 |
| `IsDone` / `IsSucceeded` / `Error` / `Progress` | 状态 |
| `Bundle` | 包创建请求产出的 `AssetBundle` |
| `Result` / `AllResults` | 主资源 / 子资源集合 |
| `Scene` | 场景 |
| `NativeOperation` | 本机 `AsyncOperation` |
| `AllowSceneActivation { set; }` | 场景延迟激活 |

#### 5.8.3 内置实现

- `UnityAssetEngine`：`AssetBundle.LoadFromMemoryAsync` + `LoadAssetAsync` / `LoadAssetWithSubAssetsAsync` + `SceneManager.LoadSceneAsync`。
- `EditorAssetEngine`（仅 `UNITY_EDITOR`）：`AssetDatabase` 直读。包创建请求立即成功，不读磁盘；`UnloadBundle` 为空实现。

`UnityAssetEngine.TryResolveLoadName` 是 `virtual`，可以直接覆写做加载名映射：

```csharp
using NextAsset.Loading;

public sealed class SuffixRemapEngine : UnityAssetEngine
{
    public override bool TryResolveLoadName(string address, string assetName, out string loadName)
    {
        // 例如清单里记录的是带扩展名的文件名，而包内键不带扩展名
        int dot = assetName.LastIndexOf('.');
        loadName = dot > 0 ? assetName.Substring(0, dot) : assetName;
        return !string.IsNullOrEmpty(loadName);
    }
}
```

`EditorAssetEngine` 的 `SetAddressPathMap` 见 5.2.2。

## 6. 清单

命名空间：`NextAsset.Manifest`。

清单回答两个问题：寻址键对应哪个包条目，包条目对应磁盘上的哪个文件。

### 6.1 模型

#### `PackageManifest`

```csharp
public PackageManifest(
    int formatVersion,
    string packageName,
    string packageVersion,
    AssetEntry[] assets,
    BundleEntry[] bundles,
    EFileNameStyle outputNameStyle = EFileNameStyle.BundleName);
```

| 成员 | 说明 |
|---|---|
| `CurrentFormatVersion = 4` | 当前写出、且读取端唯一接受的版本 |
| `FormatVersion` / `PackageName` / `PackageVersion` / `OutputNameStyle` | 只读元数据 |
| `Assets` / `Bundles` | 条目数组 |
| `BuildIndices()` | 重建三张索引：寻址键、包名、包标识 |
| `TryGetAsset(string address, out AssetEntry entry)` | 按寻址键查询；输入统一小写 |
| `TryGetBundle(string bundleName, out BundleEntry entry)` | 按包名查询 |
| `TryGetBundleByIdentifier(string bundleIdentifier, out BundleEntry entry)` | 按包标识查询；当前包标识默认等于包名 |

`BuildIndices` 遇到重复地址（`PackageManifest.cs:75`）或重复包名（`:87`）直接抛 `ArgumentException`，不静默覆盖；收集阶段应先由 `AddressConflictChecker` 拦住重复。

#### `AssetEntry`

```csharp
public AssetEntry(string address, int bundleIndex, string assetName, string assetPath, int[] dependencyBundleIndices);
public AssetEntry(string address, int bundleIndex, string assetName, int[] dependencyBundleIndices);  // 加载键取展示名

public string Address { get; }
public int BundleIndex { get; }
public string AssetName { get; }
public string AssetPath { get; }
public int[] DependencyBundleIndices { get; }
```

- `AssetName` 是包内展示名。真机清单里是资源文件名（带扩展名）；编辑器模拟清单里场景条目保留工程路径，其余资源仍是文件名。
- `AssetPath` 是包内加载键（v4 起独立于展示名）。真机清单里是小写完整资源路径；传空则由构造函数回落成 `AssetName`，因此 4 参数构造出来的条目按展示名加载。
- `DependencyBundleIndices` 是依赖包在 `Bundles` 数组里的下标。

#### `BundleEntry`

```csharp
public BundleEntry(string bundleName, string fileHash, long fileSize, string[] assetAddresses, string[] tags);
public BundleEntry(string bundleName, string fileHash, uint fileCrc, long fileSize, string[] assetAddresses, string[] tags);

public string BundleName { get; }
public string FileHash { get; }        // 内容哈希；构建侧是 MD5 小写 32 位
public uint FileCrc { get; }           // 文件 CRC32
public long FileSize { get; }
public string[] AssetAddresses { get; }
public string[] Tags { get; }
public string GetFileName(EFileNameStyle style);
```

`GetFileName` 按清单记录的命名样式求磁盘文件名。构建端与运行端共用同一实现，避免算法分叉。

### 6.2 二进制格式与完整性

字段顺序（小端）：

```text
int32   格式版本
string  包名
string  包版本
int32   包体命名样式
int32   资源条目数
  重复：string 寻址键 / int32 包下标 / string 包内加载名 / string 包内加载键 / int32 数组 依赖包下标
int32   包条目数
  重复：string 包名 / string 文件哈希 / uint32 CRC32 / int64 文件大小
        / string 数组 包内主资源寻址键 / string 数组 标签
int32   原生文件计数 + 条目（已移除能力的遗留段）
uint32  明文 CRC32（小端）
```

`string` 与数组都是「int32 长度 + 内容」。读取端遇到越界、长度不符或版本不等于 `CurrentFormatVersion` 一律失败，不返回半填充对象；没有按版本号分叉的兼容读取，抬版本号同时要重新构建全部产物。唯一的例外是末尾的原生文件段：写端计数恒为 0，读端仍按布局读满 `string 寻址键 / string 文件名 / int64 大小 / uint32 CRC32` 并丢弃，使同版本号但带条目的历史产物照常加载。

完整性：

```csharp
byte[] wrapped = IntegrityCheck.Wrap(payload);       // 尾部追加 CRC32
IntegrityCheck.TryUnwrap(wrapped, out byte[] plain, out string error);
```

`ManifestSerializer.ToBytes` 已经包含 `Wrap`；`ManifestDeserializer.TryRead` 在 `VerifyIntegrity = true`（默认）时先解包校验。校验失败不会产生清单对象。

| 方法 | 签名 |
|---|---|
| 写 | `static byte[] ManifestSerializer.ToBytes(PackageManifest manifest)` |
| 读 | `static bool ManifestDeserializer.TryRead(byte[] data, ManifestReadOptions options, out PackageManifest manifest, out string error)` |
| 包装 | `static byte[] IntegrityCheck.Wrap(byte[] payload)` |
| 解包 | `static bool IntegrityCheck.TryUnwrap(byte[] data, out byte[] payload, out string error)` |

### 6.3 读写示例

#### 6.3.1 手工构造清单

```csharp
using System;
using System.IO;
using NextAsset.Manifest;

public static class ManifestExample
{
    public static byte[] Build()
    {
        var assets = new[]
        {
            new AssetEntry("ui/home", 0, "home.prefab", "assets/nextasset/samples/ui/home.prefab", Array.Empty<int>()),
            new AssetEntry("config/app", 1, "app.json", "assets/nextasset/samples/config/app.json", new[] { 0 }),
        };

        var bundles = new[]
        {
            new BundleEntry(
                bundleName: "ui_home",
                fileHash: "0123456789abcdef0123456789abcdef",
                fileCrc: 0x1a2b3c4du,
                fileSize: 1024,
                assetAddresses: new[] { "ui/home" },
                tags: new[] { "ui", "first-package" }),

            new BundleEntry(
                bundleName: "config_app",
                fileHash: "fedcba9876543210fedcba9876543210",
                fileCrc: 0u,                    // 0 表示下载端退回按 FileHash 校验
                fileSize: 256,
                assetAddresses: new[] { "config/app" },
                tags: Array.Empty<string>()),
        };

        var manifest = new PackageManifest(
            PackageManifest.CurrentFormatVersion,
            "core",
            "1.0.0",
            assets,
            bundles,
            EFileNameStyle.HashName);

        return ManifestSerializer.ToBytes(manifest);
    }
}
```

#### 6.3.2 解析清单

```csharp
using NextAsset.Manifest;

public static bool TryLoad(byte[] bytes, out PackageManifest manifest, out string error)
{
    return ManifestDeserializer.TryRead(bytes, ManifestReadOptions.Default, out manifest, out error);
}
```

带解密：

```csharp
var options = new ManifestReadOptions
{
    VerifyIntegrity = true,
    Decrypt = true,
    Decryptor = new MyManifestDecryptor(),
    PackageName = "core",
};

ManifestDeserializer.TryRead(bytes, options, out PackageManifest manifest, out string error);
```

`ManifestReadOptions.Default` 每次返回新实例，避免共享可变状态。

#### 6.3.3 可读 JSON

```csharp
using System.IO;
using NextAsset.Manifest;

string json = ManifestJsonSerializer.ToJson(manifest);
File.WriteAllText("core_1.0.0.json", json);

ManifestJsonSerializer.TryParse(json, out ManifestJson parsed, out string error);
```

`ManifestJson` 字段与二进制一一对应，额外带 `FileName`（按命名样式派生）和 `OutputNameStyle` 的枚举名。它只用于排查和外部工具，不参与运行期加载。

示例 JSON 片段：

```json
{
  "FormatVersion": 2,
  "PackageName": "core",
  "PackageVersion": "1.0.0",
  "OutputNameStyle": "BundleName_HashName",
  "Assets": [
    {
      "Address": "ui/home",
      "BundleIndex": 0,
      "AssetName": "home.prefab",
      "DependencyBundleIndices": []
    }
  ],
  "Bundles": [
    {
      "BundleName": "ui_home",
      "FileName": "ui_home_0123456789abcdef0123456789abcdef",
      "FileHash": "0123456789abcdef0123456789abcdef",
      "FileCrc": 439041101,
      "FileSize": 1024,
      "AssetAddresses": ["ui/home"],
      "Tags": ["ui", "first-package"]
    }
  ]
}
```

#### 6.3.4 版本记录与包哈希

```csharp
using NextAsset.Manifest;

PackageVersionFile.WriteVersion("core.version", "1.0.0");
EFileReadStatus status = PackageVersionFile.TryReadVersion("core.version", out string version);

PackageVersionFile.WriteHash("core_1.0.0.hash", "1a2b3c4d");
PackageVersionFile.TryReadHash("core_1.0.0.hash", out string hash);
```

`EFileReadStatus`：`Found`、`NotFound`、`Empty`。写入会覆盖为单行文本并追加换行；目录不存在时自动创建。

### 6.4 寻址规则

`AddressRules` 的求值顺序：

1. 显式映射（`AddExplicitMapping`）。
2. 文件夹前缀重写（`AddFolderRule`，更长的源前缀优先）。
3. 按文件名（`SetFileNameAddressing`，在重写结果上取最后一段去扩展名；启用后对所有路径生效）。
4. 去扩展名相对路径（默认）。

结果统一转小写。

```csharp
using NextAsset.Manifest;

var rules = new AddressRules();
rules.AddExplicitMapping("Assets/UI/Home.prefab", "ui/home");
rules.AddFolderRule("Assets/UI", "ui");

rules.Evaluate("Assets/UI/Home.prefab");      // ui/home       （显式映射优先）
rules.Evaluate("Assets/UI/Icon.png");         // ui/icon       （文件夹前缀重写）
rules.Evaluate("Assets/Audio/Bgm.ogg");       // assets/audio/bgm（默认去扩展名）

var fileNameRules = new AddressRules();
fileNameRules.SetFileNameAddressing();
fileNameRules.Evaluate("Assets/UI/Icon.png"); // icon          （按文件名，优先于默认相对路径）
```

依赖闭包里没有独立寻址规则的资源使用 `AddressRules.FullPathAddress`：完整工程路径、保留扩展名、小写。保留扩展名是必需的，否则同目录同名的 `.mat` 与 `.tif` 会得到同一个键。

冲突检测：

```csharp
List<AddressConflict> conflicts = AddressConflictChecker.FindConflicts(pathToAddress);
foreach (AddressConflict conflict in conflicts)
{
    Debug.LogError(conflict.Address + " <- " + string.Join(", ", conflict.SourcePaths));
}
```

### 6.5 命名规则

#### 6.5.1 包体命名

`EFileNameStyle`（数值与 YooAsset 一致）：

| 值 | 数值 | 规则 |
|---|---|---|
| `HashName` | 0 | 只用内容哈希，扩展名沿用包名的扩展名 |
| `BundleName` | 1 | 只用包名 |
| `BundleName_HashName` | 2 | 包名 + `_` + 哈希，哈希插在扩展名之前 |

```csharp
BundleFileNaming.GetFileName(EFileNameStyle.BundleName, "ui_home.bundle", "abc");
// ui_home.bundle

BundleFileNaming.GetFileName(EFileNameStyle.BundleName_HashName, "ui_home.bundle", "abc");
// ui_home_abc.bundle

BundleFileNaming.GetFileName(EFileNameStyle.HashName, "ui_home.bundle", "abc");
// abc.bundle
```

样式非法或包名为空时抛异常；历史清单缺少该字段时按 `BundleName` 处理。

#### 6.5.2 包级产物命名

`PackageFileNaming` 的常量：

| 常量 | 值 |
|---|---|
| `ManifestBinaryExtension` | `.bytes` |
| `ManifestJsonExtension` | `.json` |
| `PackageHashExtension` | `.hash` |
| `PackageVersionExtension` | `.version` |
| `BuildReportExtension` | `.report` |
| `SimulateManifestExtension` | `.simulate.bytes` |
| `RedundancyReportExtension` | `.redundancy.txt` |
| `CriticalBudgetReportExtension` | `.critical-budget.txt` |

方法：

| 方法 | 结果 |
|---|---|
| `GetManifestBinaryFileName(pkg, ver)` | `pkg_ver.bytes` |
| `GetManifestJsonFileName(pkg, ver)` | `pkg_ver.json` |
| `GetPackageHashFileName(pkg, ver)` | `pkg_ver.hash` |
| `GetPackageVersionFileName(pkg)` | `pkg.version` |
| `GetBuildReportFileName(pkg, ver)` | `pkg_ver.report` |
| `GetSimulateManifestFileName(pkg, ver)` | `pkg_ver.simulate.bytes` |
| `GetRedundancyReportFileName(pkg, ver)` | `pkg_ver.redundancy.txt` |
| `GetCriticalBudgetReportFileName(pkg, ver)` | `pkg_ver.critical-budget.txt` |
| `Sanitize(pkg)` | 把 `/` 与 `\` 替换为 `_`；空包名回落 `core` |

### 6.6 清单解密

运行期挂载点：

```csharp
namespace NextAsset.Manifest
{
    public interface IManifestDecryptor
    {
        bool TryDecrypt(byte[] encrypted, string packageName, out byte[] decrypted, out string error);
    }
}
```

示例（XOR 只用于演示接线，生产环境用真实算法）：

```csharp
using NextAsset.Manifest;

public sealed class XorManifestDecryptor : IManifestDecryptor
{
    private readonly byte m_Key;

    public XorManifestDecryptor(byte key)
    {
        m_Key = key;
    }

    public bool TryDecrypt(byte[] encrypted, string packageName, out byte[] decrypted, out string error)
    {
        if (encrypted == null || encrypted.Length == 0)
        {
            decrypted = null;
            error = "密文为空";
            return false;
        }

        decrypted = new byte[encrypted.Length];
        for (int i = 0; i < encrypted.Length; i++)
        {
            decrypted[i] = (byte)(encrypted[i] ^ m_Key);
        }

        error = string.Empty;
        return true;
    }
}
```

装配：

```csharp
var options = new ManifestReadOptions
{
    VerifyIntegrity = true,
    Decrypt = true,
    Decryptor = new XorManifestDecryptor(0x5A),
    PackageName = "core",
};

ManifestDeserializer.TryRead(encryptedBytes, options, out PackageManifest manifest, out string error);
```

顺序是「先解密、再校验 CRC、再解析」。构建侧对应 `IManifestEncryptor`（见 11.12）。

## 7. 下载与热更新

命名空间：`NextAsset.Download`。

### 7.1 组成

| 类型 | 职责 |
|---|---|
| `RemoteService` | 由基础地址与包名拼出版本、清单、包体三类 URL |
| `RemoteVersionOperation` | 请求 `{包名}.version`，解析版本字符串 |
| `UpdateManifestOperation` | 请求清单、解密、校验、解析并落地 |
| `IDownloadBackend` | 单次传输的发起、查询、取消 |
| `DownloadTask` | 一个包文件的完整生命周期：传输、校验、写盘、重试、续传 |
| `DownloadTaskRegistry` | 同一包名只保留一个任务，维护请求者计数 |
| `DownloadScheduler` | 并发、VIP 车道、每帧启动上限、老化 |
| `DownloadStatistics` | 实时汇总总量、完成量、失败量、字节数与进度 |
| `DownloaderOperation` | 业务入口：批量建任务、聚合进度、暂停/恢复/取消 |

传输数据流：

```text
DownloaderOperation.FromTags / FromAssetAddresses
  -> DownloadTaskRegistry.Acquire
  -> DownloadScheduler.Submit
  -> Tick：按槽位准入 -> DownloadTask.StartTransfer
  -> DownloadTask.Step：查询后端 -> 累积字节 -> 校验 -> 写入可写来源
```

### 7.2 完整热更新流程

下面的协程是「版本 -> 清单 -> 下载 -> 建包」的最小完整实现。每一步都手动 `Tick`，不依赖 `AsyncOperationSystem` 的自动驱动。

```csharp
using System.Collections;
using NextAsset.Download;
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Platforms;
using UnityEngine;

public sealed class HotUpdate : MonoBehaviour
{
    private ResourcePackage m_Package;


    public IEnumerator Run(string packageName, string baseUrl)
    {
        var service = new RemoteService(baseUrl, packageName);
        IDownloadBackend backend = new UnityWebDownloadBackend();

        // 平台桥接为「不可用」时必须传 null，否则来源工厂会装配一个所有能力都失败的平台来源。
        IPlatformBridge bridge = PlatformBridgeSelector.Select();
        if (bridge is UnavailablePlatformBridge)
        {
            bridge = null;
        }

        FileAccessSet set = FileAccessFactory.Create(
            EFileAccessMode.Online, packageName, bridge, decryptor: null);

        // 1. 取远端版本
        var versionOp = new RemoteVersionOperation(service, backend);
        versionOp.Begin();
        while (!versionOp.IsDone)
        {
            versionOp.Tick();
            yield return null;
        }

        if (!versionOp.IsSucceeded)
        {
            Debug.LogError("版本请求失败: " + versionOp.Error);
            yield break;
        }

        // 2. 下载并校验清单，成功后落到可写来源
        var manifestOp = new UpdateManifestOperation(
            service, versionOp.Version, backend, set.Writable);
        manifestOp.Begin();
        while (!manifestOp.IsDone)
        {
            manifestOp.Tick();
            yield return null;
        }

        if (!manifestOp.IsSucceeded)
        {
            Debug.LogError("清单更新失败: " + manifestOp.Error);
            yield break;
        }

        // 3. 下载清单里的全部包体（空标签数组表示全部）
        DownloaderOperation downloader = DownloaderOperation.FromTags(
            manifestOp.Manifest,
            System.Array.Empty<string>(),
            service,
            DownloadSettings.Default,
            backend,
            set.Writable);

        downloader.Begin();
        while (!downloader.IsDone)
        {
            downloader.Tick();

            DownloadStatistics stats = downloader.Statistics;
            Debug.Log($"{stats.CompletedCount}/{stats.TotalCount} " +
                      $"{stats.CompletedBytes}/{stats.TotalBytes} {stats.Progress:P1}");

            yield return null;
        }

        if (!downloader.IsSucceeded)
        {
            Debug.LogError("下载失败: " + downloader.Error);
            yield break;
        }

        // 4. 用清单对象建包。清单已经由 UpdateManifestOperation 校验并落盘。
        if (NextAssetSystem.GetPackage(packageName) != null)
        {
            NextAssetSystem.DestroyPackage(packageName);
        }

        m_Package = NextAssetSystem.CreatePackage(
            packageName,
            EPackageMode.Online,
            manifestOp.Manifest,
            set.ReadOnly,
            set.Writable,
            engine: null,
            settings: LoadingSettings.Default);

        // 5. 正常加载
        AssetHandle handle = m_Package.LoadAssetAsync("ui/home", typeof(GameObject), 0);
        while (!handle.IsDone)
        {
            yield return null;
        }

        if (handle.IsFailed)
        {
            Debug.LogError(handle.Error);
        }
        else if (handle.Asset is GameObject prefab)
        {
            Instantiate(prefab);
        }

        handle.Release();
    }
}
```

如果要统一走 `PackageInitializeOperation`，把第 4 步换成：

```csharp
FileAccessResult<byte[]> read = set.Writable.ReadAllBytes(manifestOp.ManifestFilePath);
if (!read.Success)
{
    Debug.LogError(read.Error);
    yield break;
}

byte[] manifestBytes = read.Value;

var init = new PackageInitializeOperation(
    packageName, EPackageMode.Online, manifestBytes, bridge, decryptor: null);
if (!init.WaitForCompletion())
{
    Debug.LogError(init.Error);
    yield break;
}

m_Package = init.Package;
```

`UpdateManifestOperation.ManifestFilePath` 是清单在可写来源里的文件名，等于 `{包名}_{版本}.bytes`。

### 7.3 `RemoteService` 与两个请求原语

#### 7.3.1 `RemoteService`

```csharp
public RemoteService(string baseUrl, string packageName);

public string BaseUrl { get; }        // 去掉末尾 /
public string PackageName { get; }
public string GetVersionUrl();        // {Base}/{包名}.version
public string GetManifestUrl(string version);   // {Base}/{包名}_{版本}.bytes
public string GetBundleUrl(string fileName);    // {Base}/{fileName}
```

`GetBundleUrl` 的参数是物理文件名，不是逻辑包名。清单里用 `BundleEntry.GetFileName(manifest.OutputNameStyle)` 求它。

#### 7.3.2 `RemoteRequestOperation`

公共骨架，`RemoteVersionOperation` 与 `UpdateManifestOperation` 都继承它。

| 成员 | 说明 |
|---|---|
| `Begin()` | 调用 `Start()`，发起请求；重复调用无副作用 |
| `Tick()` | 查询后端；进行中把进度置 0.5，完成时交给子类处理，失败时置错误 |

它不自己每帧跑。必须手动循环 `Tick()`，或 `AsyncOperationSystem.Submit(op)` 后让调度器每帧 `Step()`。

失败错误前缀是 `<标签>请求发起失败：`、`<标签>请求查询失败：`、`<标签>请求失败：`；标签是 `版本` 或 `清单`。

#### 7.3.3 `RemoteVersionOperation`

```csharp
public RemoteVersionOperation(RemoteService service, IDownloadBackend backend);
public string Version { get; }   // 未成功时为空
```

响应体按 UTF-8 解码并 `Trim()`。空内容失败。

#### 7.3.4 `UpdateManifestOperation`

```csharp
public UpdateManifestOperation(
    RemoteService service,
    string version,
    IDownloadBackend backend,
    IFileAccess writable,
    IManifestDecryptor decryptor = null,
    ManifestReadOptions options = null);

public string ManifestFilePath { get; }
public PackageManifest Manifest { get; }
```

成功条件：后端返回 `Completed`，`ManifestDeserializer.TryRead` 通过，且 `writable.WriteAllBytes(ManifestFilePath, data)` 成功。解析失败不会写清单；写入失败会以 `清单落地失败：...` 报告。

`decryptor` 非空时会把读取选项的 `Decrypt` 置 `true` 并覆盖 `Decryptor`；`PackageName` 始终取 `service.PackageName`。

### 7.4 `DownloaderOperation`

#### 7.4.1 构造

推荐用包级工厂：远端地址、可写来源、后端与设置都已经收在包实例上，调用方只需要给标签与两个数字。

```csharp
public DownloaderOperation CreateDownloaderFromTags(
    string[] tags = null,             // null 或空数组表示全部包体
    int totalConcurrency = 8,         // ≥3 时留 2 个 VIP 槽位，1-2 不留
    int maxRetries = 3,
    IDownloadBackend backend = null,  // 默认 UnityWebDownloadBackend
    bool skipUpToDate = true,         // 跳过本地已存在且大小一致的包
    Func<double> timeProvider = null);

DownloaderOperation downloader = package.CreateDownloaderFromTags(new[] { "ui" });
downloader.Begin();                   // 构造不自动开始传输
```

只有联机（`Online`）模式的包能建下载器：离线与编辑器模拟没有远端地址也没有可写沙箱，
调用会抛 `InvalidOperationException` 并说明理由。包没有远端地址时同样显式拒绝。

需要逐项控制时用下面的构造函数：

```csharp
public DownloaderOperation(
    DownloadSettings settings,
    IDownloadBackend backend,
    IFileAccess writable,
    Func<double> timeProvider = null,
    int requesterPriority = 0,
    string requesterId = "downloader");
```

| 属性 | 说明 |
|---|---|
| `Statistics` | 聚合统计 |
| `Scheduler` | 内部下载调度器 |
| `Registry` | 任务登记表 |
| `Tasks` | 任务列表 |

#### 7.4.2 静态构造

```csharp
public static DownloaderOperation FromTags(
    PackageManifest manifest,
    string[] tags,
    RemoteService service,
    DownloadSettings settings,
    IDownloadBackend backend,
    IFileAccess writable,
    Func<double> timeProvider = null);

public static DownloaderOperation FromAssetAddresses(
    PackageManifest manifest,
    string[] addresses,
    RemoteService service,
    DownloadSettings settings,
    IDownloadBackend backend,
    IFileAccess writable,
    Func<double> timeProvider = null);
```

- `FromTags`：命中任一标签的包条目都建任务；`tags` 为空表示全部包（`MatchesTags` 对空数组返回 `true`）。
- `FromAssetAddresses`：按寻址键找到包条目，并递归加入 `DependencyBundleIndices`；找不到的地址静默跳过。

两者都只建任务，不开始传输。按资源建任务：

```csharp
DownloaderOperation downloader = DownloaderOperation.FromAssetAddresses(
    manifest,
    new[] { "ui/home", "config/app" },
    service,
    DownloadSettings.Default,
    backend,
    set.Writable);
```

#### 7.4.3 手动提交单个任务

```csharp
var request = new DownloadRequest(
    bundleName: "ui_home",
    fileName: "ui_home_0123456789abcdef",
    url: service.GetBundleUrl("ui_home_0123456789abcdef"),
    fileHash: "0123456789abcdef0123456789abcdef",
    fileCrc: 0x1a2b3c4du,
    fileSize: 1024);

DownloadTask task = downloader.Submit(request, requesterId: "battle", priority: 500);
```

`Submit` 会走 `DownloadTaskRegistry.Acquire`：

- 同一逻辑包名已有未终结任务时，只增加请求者计数并提升有效优先级，不新建任务。
- 没有任务时新建，并提交给内部 `DownloadScheduler`。

#### 7.4.4 开始、推进、完成

```csharp
downloader.Begin();              // 启动自身；空任务集合直接成功

while (!downloader.IsDone)
{
    downloader.Tick();           // 推进内部调度器
    yield return null;
}
```

完成判定：

- 所有任务都进入终结状态（成功、失败、取消）。
- `Statistics.FailedCount > 0` 时整体失败，错误为 `下载失败：a,b`。
- 否则整体成功。取消不算失败。

> 注意：`Begin()` 直接调用 `Start()`，不经过 `AsyncOperationSystem`。如果改用 `AsyncOperationSystem.Submit(downloader)`，不要再调 `Begin()`。

#### 7.4.5 暂停、恢复、取消

| 方法 | 行为 |
|---|---|
| `Pause(task)` | 传输中或等待中的任务进入 `Paused`，保留已收内容 |
| `Resume(task)` | `Paused` -> `Waiting`，由调度器重新准入 |
| `Cancel(task)` | 终止传输、清空内存镜像、删除临时文件 |
| `PauseAll()` / `ResumeAll()` / `CancelAll()` | 对全部任务执行 |

任务级 API 也可以直接用：`task.Pause()`、`task.Resume()`、`task.Cancel()`。

```csharp
DownloadTask task = downloader.Tasks[0];
downloader.Pause(task);
downloader.Resume(task);
downloader.Cancel(task);
```

#### 7.4.6 请求者计数

```csharp
DownloadTask task = downloader.Submit(request, "battle", 500);
downloader.Submit(request, "preload", 0);          // 同一任务，请求者 +1
downloader.Release("ui_home", "battle");           // -1

downloader.Release("ui_home", "preload");          // 归零：取消任务并清理产物
```

请求者归零时任务被取消，错误先写 `已取消`，再被 `请求者已全部释放` 覆盖。整体下载器仍可能判定为成功，因为取消不是失败。

#### 7.4.7 底层任务与调度器

大多数业务用 `DownloaderOperation` 即可。需要单文件控制或自定义调度时，可以直接用下面这些类型。

`DownloadTask`：

| 成员 | 说明 |
|---|---|
| `DownloadTask(DownloadRequest request, DownloadSettings settings, IDownloadBackend backend, IFileAccess writable, Func<double> timeProvider = null, int basePriority = 0)` | 构造；通常由 `DownloadTaskRegistry.Acquire` 创建 |
| `BundleName` / `FileName` / `Url` / `TargetPath` / `TempPath` | 标识与路径 |
| `TotalBytes` / `DownloadedBytes` / `Progress` | 字节与进度 |
| `State` / `Error` / `IsTerminal` | 状态 |
| `EffectivePriority` / `RequesterCount` | 优先级与请求者 |
| `AddRequester(string, int)` / `RemoveRequester(string)` | 请求者计数 |
| `Pause()` / `Resume()` / `Cancel()` | 生命周期控制 |
| `CanStart(double now)` | 调度器准入判断 |
| `StartTransfer()` / `Step()` | 发起与推进传输 |

`DownloadTaskRegistry`：

| 成员 | 说明 |
|---|---|
| `DownloadTaskRegistry(DownloadSettings settings, IDownloadBackend backend, IFileAccess writable, Func<double> timeProvider = null, DownloadStatistics statistics = null, DownloadScheduler scheduler = null)` | 构造 |
| `Statistics` / `Tasks` | 统计与任务列表 |
| `Acquire(DownloadRequest, string requesterId, int priority)` | 取或建任务；同包递增请求者 |
| `Release(string bundleName, string requesterId)` | 释放请求者 |

`DownloadScheduler`：

| 成员 | 说明 |
|---|---|
| `DownloadScheduler(DownloadSettings settings, Func<double> timeProvider = null, DownloadStatistics statistics = null)` | 构造 |
| `Settings` / `Statistics` | 设置与统计 |
| `RunningCount` / `PendingCount` / `RunningNormalCount` / `RunningVipCount` | 计数 |
| `Tasks` | 登记过的全部任务 |
| `Submit(DownloadTask)` | 入队 |
| `Cancel(DownloadTask)` / `Pause(DownloadTask)` / `Resume(DownloadTask)` | 生命周期 |
| `GetLane(DownloadTask)` / `GetEffectivePriority(DownloadTask)` | 车道与有效优先级 |
| `Tick()` | 准入、推进与回收 |

### 7.5 统计与进度 UI

`DownloadStatistics` 的属性每次都从任务状态实时读取，不需要刷新：

| 成员 | 说明 |
|---|---|
| `TotalCount` / `CompletedCount` / `FailedCount` | 任务计数 |
| `TotalBytes` | 所有 `FileSize > 0` 的任务大小之和 |
| `CompletedBytes` | 所有任务 `DownloadedBytes` 之和；是下载字节高水位 |
| `Progress` | `CompletedBytes / TotalBytes`，上限 1 |
| `FailedBundles` | 失败任务的逻辑包名列表 |
| `Tasks` | 任务列表 |

```csharp
void Update()
{
    if (m_Downloader == null || m_Downloader.IsDone)
    {
        return;
    }

    m_Downloader.Tick();

    DownloadStatistics stats = m_Downloader.Statistics;
    m_ProgressBar.value = stats.Progress;
    m_Label.text = $"{stats.CompletedCount}/{stats.TotalCount} " +
                   $"{stats.CompletedBytes / 1024}KB/{stats.TotalBytes / 1024}KB";
}
```

### 7.6 下载后端

#### 7.6.1 接口

```csharp
public interface IDownloadBackend
{
    bool TryStart(string url, long startOffset, out string requestId, out string error);
    bool TryQuery(string requestId, out DownloadBackendProgress progress, out string error);
    bool TryCancel(string requestId, out string error);
}
```

`DownloadBackendProgress`：

| 成员 | 说明 |
|---|---|
| `Status` | `Pending` / `Completed` / `Failed` |
| `Data` | 从 `ServedFromOffset` 起的累计字节 |
| `ServedFromOffset` | 服务端实际开始服务的偏移；支持区间时等于请求起点，忽略区间时为 0 |
| `TotalLength` | 整文件长度；未知为 -1 |
| `Error` | 失败描述 |

静态构造：`Pending(offset, total, data)`、`Completed(data, offset, total)`、`Failed(error, offset, total, data)`。

#### 7.6.2 `UnityWebDownloadBackend`

- `TryStart` 发 `GET`；`startOffset > 0` 时加 `Range: bytes=<offset>-`。
- `TryQuery` 在传输中返回已收字节与 `TotalLength = -1`。
- 响应码 206 时 `ServedFromOffset = 请求起点`；其他成功响应按整文件处理，起点为 0。
- `Content-Range` 可解析时取总长度，否则用 `起点 + 数据长度`。
- 失败描述格式：`HTTP <code>：<error>`。
- `timeout = 0`，不设超时。

#### 7.6.3 自定义后端

后端只需要回答三个问题：能不能开始、当前收到多少、能不能取消。下面是一个内存后端，按 URL 立即返回内容；它演示了 `ServedFromOffset` 必须如实报告：

```csharp
using System;
using System.Collections.Generic;
using NextAsset.Download;

public sealed class MemoryBackend : IDownloadBackend
{
    private sealed class Session
    {
        public byte[] Content;
        public long Offset;
        public bool Cancelled;
    }

    private readonly Dictionary<string, byte[]> m_Files;
    private readonly Dictionary<string, Session> m_Sessions = new Dictionary<string, Session>();
    private int m_NextId;

    public MemoryBackend(Dictionary<string, byte[]> files)
    {
        m_Files = files;
    }

    public bool TryStart(string url, long startOffset, out string requestId, out string error)
    {
        requestId = null;
        if (!m_Files.TryGetValue(url, out byte[] content))
        {
            error = "URL 不存在: " + url;
            return false;
        }

        if (startOffset < 0 || startOffset > content.Length)
        {
            error = "偏移越界";
            return false;
        }

        m_NextId++;
        requestId = "mem-" + m_NextId;
        m_Sessions[requestId] = new Session { Content = content, Offset = startOffset };
        error = string.Empty;
        return true;
    }

    public bool TryQuery(string requestId, out DownloadBackendProgress progress, out string error)
    {
        if (!m_Sessions.TryGetValue(requestId, out Session session))
        {
            progress = default;
            error = "未知请求: " + requestId;
            return false;
        }

        if (session.Cancelled)
        {
            progress = DownloadBackendProgress.Failed("已取消", session.Offset, session.Content.Length, Array.Empty<byte>());
            error = string.Empty;
            return true;
        }

        int length = (int)(session.Content.Length - session.Offset);
        var data = new byte[length];
        Array.Copy(session.Content, session.Offset, data, 0, length);

        m_Sessions.Remove(requestId);
        progress = DownloadBackendProgress.Completed(data, session.Offset, session.Content.Length);
        error = string.Empty;
        return true;
    }

    public bool TryCancel(string requestId, out string error)
    {
        if (m_Sessions.TryGetValue(requestId, out Session session))
        {
            session.Cancelled = true;
            m_Sessions.Remove(requestId);
            error = string.Empty;
            return true;
        }

        error = "未知请求: " + requestId;
        return false;
    }
}
```

### 7.7 设置、重试与校验

#### 7.7.1 `DownloadSettings`

```csharp
public DownloadSettings(
    int totalConcurrency = 8,
    int vipReservedSlots = 2,
    int maxStartsPerFrame = 4,
    int maxRetries = 3,
    double[] backoffSeconds = null,
    double agingIntervalSeconds = 5.0,
    int agingBoostPerStep = 100,
    int agingMaxBoost = 900,
    Func<byte[], string> hashProvider = null);
```

| 属性 | 默认 | 说明 |
|---|---|---|
| `TotalConcurrency` | 8 | 总并发 |
| `VipReservedSlots` | 2 | VIP 预留；`NormalConcurrency = TotalConcurrency - VipReservedSlots` |
| `MaxStartsPerFrame` | 4 | 每帧最多启动任务数 |
| `MaxRetries` | 3 | 传输失败重试次数 |
| `BackoffSeconds` | `{1, 2, 4}` | 第 n 次重试前等待；超出数组长度沿用最后一项 |
| `AgingIntervalSeconds` | 5.0 | 普通车道老化间隔 |
| `AgingBoostPerStep` | 100 | 每次老化提升 |
| `AgingMaxBoost` | 900 | 老化上限 |
| `HashProvider` | `DownloadHash.Compute` | 内容哈希口径；`FileCrc` 为 0 时改用它校验 |

构造校验：并发为正、VIP 在 `0..TotalConcurrency`、每帧上限为正、重试非负、老化参数合法。

`DownloadHash.Compute(byte[])` 返回标准 CRC32 的小写八位十六进制。

#### 7.7.2 校验顺序

1. 有 `FileSize > 0`：先比对长度，不符直接失败。
2. `FileCrc != 0`：按 CRC32 校验。
3. 否则按 `HashProvider` 与 `FileHash` 比较（大小写不敏感）。

错误文本：

- `文件大小不符：期望 X，实际 Y`
- `CRC32 不符：期望 xxxxxxxx，实际 xxxxxxxx`
- `内容哈希不符：期望 X，实际 Y`

#### 7.7.3 重试与续传

- 发起失败、查询失败、后端返回 `Failed` 都走重试。
- 未超过 `MaxRetries` 时回到 `Waiting`，按退避时间等待；超过后失败，错误前缀 `重试次数已耗尽：`。
- 重试从内存镜像的当前长度继续，向后端传 `startOffset`。
- 服务端忽略区间并返回整文件时，`ServedFromOffset = 0`，任务整体替换内容，不会拼接出错误文件。
- 服务端报告的起点大于已收内容时直接失败：`服务端起始偏移超出已收内容：...`。
- 写盘失败立即失败，不重试。

续传状态只在内存里，不读取任何既有临时文件。应用重启后从零开始；首次发起传输会删除残留的 `<文件名>.downloading`。

### 7.8 模拟后端

```csharp
public SimulatedDownloadBackend(
    Func<string, byte[]> source,
    double bytesPerSecond,
    Func<double> timeProvider = null,
    bool supportsRange = true,
    long failureInjectOffset = -1);
```

- `source` 按 URL 返回完整字节；返回 `null` 视为不存在。
- 速率按「经过时间 × bytesPerSecond」推进；`bytesPerSecond <= 0` 视为不限速。
- `supportsRange = false` 时模拟服务端忽略区间请求，`ServedFromOffset` 恒为 0。
- `failureInjectOffset >= 0` 时在指定字节位置注入一次失败，`InjectedFailureCount` 可断言。

```csharp
using System.Collections.Generic;
using System.IO;
using NextAsset.Download;

var files = new Dictionary<string, byte[]>
{
    ["https://cdn.example.com/core/ui_home"] = File.ReadAllBytes("ui_home"),
};

var backend = new SimulatedDownloadBackend(
    url => files.TryGetValue(url, out byte[] data) ? data : null,
    bytesPerSecond: 64 * 1024,
    supportsRange: true,
    failureInjectOffset: 1024);

var downloader = new DownloaderOperation(DownloadSettings.Default, backend, writable);
```

### 7.9 当前行为与限制

- 不跳过已存在的包体：每次构造任务都会重新下载并覆盖目标文件。
- 没有跨会话断点续传。
- 整个文件先保存在内存镜像里，再校验、写盘；大文件会占用等量内存。
- `RemoteRequestOperation` 的进度只有 0.5 一档，不做字节级进度。
- 平台桥接里的 `TryStartRequest` / `TryGetRequestProgress` / `TryCancelRequest` 当前没有接到下载链路上；下载只认 `IDownloadBackend`。
- `DownloaderOperation` 的取消不计入失败；需要区分「用户取消」和「全部成功」时读各任务的 `State`。

## 8. 文件访问与沙盒

命名空间：`NextAsset.FileAccess`。

运行期不直接调用 `File` / `Directory`，而是通过来源抽象访问文件，让编辑器、真机、小游戏共用同一套加载代码。所有实现都不抛异常，失败用结果对象表达。

### 8.1 `IFileAccess`

```csharp
public interface IFileAccess
{
    bool Exists(string path);
    FileAccessResult<byte[]> ReadAllBytes(string path);
    FileAccessResult<Stream> OpenRead(string path);
    FileAccessResult WriteAllBytes(string path, byte[] data);
    FileAccessResult Delete(string path);
    IReadOnlyList<string> ListFiles(string path);
    FileAccessResult<long> GetSize(string path);
}
```

| 方法 | 说明 |
|---|---|
| `Exists` | 文件是否存在；路径非法或越界返回 `false` |
| `ReadAllBytes` | 整体读取 |
| `OpenRead` | 打开只读流；调用方负责释放 |
| `WriteAllBytes` | 写入并覆盖；只读来源返回失败 |
| `Delete` | 删除；只读来源返回失败 |
| `ListFiles` | 列出目录内文件；目录不存在返回空列表；返回的是实现侧路径 |
| `GetSize` | 文件字节数 |

所有实现入口先做路径规整：分隔符统一为 `/`，折叠 `.` 与 `..`。绝对路径与越出根目录的路径返回 `路径越出来源根目录`。

### 8.2 结果类型

```csharp
public readonly struct FileAccessResult
{
    public bool Success { get; }
    public string Error { get; }
    public static readonly FileAccessResult Ok;
    public static FileAccessResult Fail(string error);
}

public readonly struct FileAccessResult<T>
{
    public bool Success { get; }
    public T Value { get; }
    public string Error { get; }
    public static FileAccessResult<T> Ok(T value);
    public static FileAccessResult<T> Fail(string error);
}
```

使用：

```csharp
FileAccessResult<byte[]> read = access.ReadAllBytes("core_1.0.0.bytes");
if (!read.Success)
{
    Debug.LogError(read.Error);
    return;
}

byte[] bytes = read.Value;
```

失败时 `Value` 是 `default`。成功时 `Error` 是空字符串。

### 8.3 内置实现

| 类型 | 构造 | 根目录 | 能力 |
|---|---|---|---|
| `BuiltinFileAccess` | `(string rootPath)` | 内置只读根 | 只读；写入/删除失败，错误 `只读来源不支持该操作` |
| `EditorFileAccess` | `(string projectRoot = null)` | 工程根，默认取 `Application.dataPath` 的父目录 | 只读；按工程相对路径读取 |
| `SandboxFileAccess` | `(string rootPath, string packageName = null)` | 沙盒根 | 读写删全部支持；拒绝越界路径 |
| `PlatformFileAccess` | `(IPlatformBridge bridge = null)` | 由平台桥决定 | 七项能力全部委托桥接 |

`SandboxFileAccess` 额外提供：

```csharp
public void SetDecryptor(IBundleDecryptor decryptor);
```

挂载后，`ReadAllBytes` 与 `OpenRead` 会解密；未挂载时读原始字节。`OpenRead` 在解密时返回 `MemoryStream`，未解密时返回 `FileStream`。

`FileAccessBase` 是物理目录来源的共享基类，实现了只读能力；自定义实现可以继承它，只覆写 `TryResolve`，需要写入时再覆写 `WriteAllBytes` / `Delete`。

### 8.4 根目录

`FileRootResolver`：

```csharp
public const string FrameworkDirectoryName = "NextAsset";
public static string ResolveBuiltinRoot(string packageName);
public static string ResolveSandboxRoot(string packageName);
```

| 环境 | 内置根 | 沙盒根 |
|---|---|---|
| 编辑器 | `<工程>/Assets/StreamingAssets/NextAsset/<包名>` | `<工程>/Library/NextAssetCache/NextAsset/<包名>` |
| 真机 | `Application.streamingAssetsPath/NextAsset/<包名>` | `Application.persistentDataPath/NextAsset/<包名>` |

`BuildPaths.GetStreamingAssetsDirectory(packageName)` 在编辑器返回同一个内置根。

平台注意：`BuiltinFileAccess` 直接用 `File` API 读内置根。Android 的 `Application.streamingAssetsPath` 是 jar URL，WebGL 的是浏览器 URL，都不是普通文件路径，`File` 读取在这些平台不可用。当前 `FileAccessFactory` 的 `Offline` / `Online` 只读来源仍是 `BuiltinFileAccess`；需要在这些平台读首包时，自行装配平台来源或自定义 `IFileAccess`。

### 8.5 来源装配 `FileAccessFactory`

```csharp
public static FileAccessSet Create(
    EFileAccessMode mode,
    string packageName,
    IPlatformBridge platformBridge = null,
    IBundleDecryptor decryptor = null);
```

| 模式 | `ReadOnly` | `Writable` |
|---|---|---|
| `EditorSimulation` | `EditorFileAccess` | `SandboxFileAccess`（可挂解密器） |
| `Offline` | `BuiltinFileAccess` | `null` |
| `Online` | `BuiltinFileAccess` | 有桥接时 `PlatformFileAccess`，否则 `SandboxFileAccess` |

`FileAccessSet` 只有两个属性：`ReadOnly`、`Writable`。

需要包体解密时把解密器传给工厂：

```csharp
FileAccessSet set = FileAccessFactory.Create(
    EFileAccessMode.Online, "core", bridge, new XorBundleDecryptor(0x5A));
```

只有 `SandboxFileAccess` 接受解密器；`PlatformFileAccess` 忽略这个参数。

注意：`platformBridge` 传 `UnavailablePlatformBridge` 时，工厂仍会创建 `PlatformFileAccess`，而它所有能力都失败。手动装配时先把不可用桥接换成 `null`：

```csharp
IPlatformBridge bridge = PlatformBridgeSelector.Select();
if (bridge is UnavailablePlatformBridge)
{
    bridge = null;
}

FileAccessSet set = FileAccessFactory.Create(EFileAccessMode.Online, "core", bridge, null);
```

`PackageInitializeOperation` 内部已经做了这个替换。

### 8.6 自定义来源

实现七个方法即可替换存储介质。下面是一个内存来源，常用于测试或小游戏虚拟文件系统：

```csharp
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NextAsset.FileAccess;

public sealed class MemoryFileAccess : IFileAccess
{
    private readonly Dictionary<string, byte[]> m_Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);

    public bool Exists(string path)
    {
        return path != null && m_Files.ContainsKey(Normalize(path));
    }

    public FileAccessResult<byte[]> ReadAllBytes(string path)
    {
        return m_Files.TryGetValue(Normalize(path), out byte[] data)
            ? FileAccessResult<byte[]>.Ok((byte[])data.Clone())
            : FileAccessResult<byte[]>.Fail("文件不存在: " + path);
    }

    public FileAccessResult<Stream> OpenRead(string path)
    {
        return m_Files.TryGetValue(Normalize(path), out byte[] data)
            ? FileAccessResult<Stream>.Ok(new MemoryStream(data, writable: false))
            : FileAccessResult<Stream>.Fail("文件不存在: " + path);
    }

    public FileAccessResult WriteAllBytes(string path, byte[] data)
    {
        if (data == null)
        {
            return FileAccessResult.Fail("写入数据为空");
        }

        m_Files[Normalize(path)] = (byte[])data.Clone();
        return FileAccessResult.Ok;
    }

    public FileAccessResult Delete(string path)
    {
        return m_Files.Remove(Normalize(path))
            ? FileAccessResult.Ok
            : FileAccessResult.Fail("文件不存在: " + path);
    }

    public IReadOnlyList<string> ListFiles(string path)
    {
        var result = new List<string>();
        string normalized = Normalize(path);
        string prefix = normalized.Length == 0 ? string.Empty : normalized.TrimEnd('/') + "/";
        foreach (string key in m_Files.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                result.Add(key);
            }
        }

        return result;
    }

    public FileAccessResult<long> GetSize(string path)
    {
        return m_Files.TryGetValue(Normalize(path), out byte[] data)
            ? FileAccessResult<long>.Ok(data.Length)
            : FileAccessResult<long>.Fail("文件不存在: " + path);
    }

    private static string Normalize(string path)
    {
        return (path ?? string.Empty).Replace('\\', '/').TrimStart('/');
    }
}
```

把它传给 `ResourcePackage`：

```csharp
using NextAsset.Loading;
using NextAsset.Utility;

var package = NextAssetSystem.CreatePackage(
    "core", EPackageMode.Offline, manifest,
    readOnly: new MemoryFileAccess(),
    writable: null,
    engine: null,
    settings: LoadingSettings.Default);
```

### 8.7 包体解密

```csharp
namespace NextAsset.FileAccess
{
    public interface IBundleDecryptor
    {
        bool TryDecrypt(string bundleName, byte[] cipher, out byte[] plain, out string error);
    }
}
```

示例（XOR 只用于演示接线）：

```csharp
using NextAsset.FileAccess;

public sealed class XorBundleDecryptor : IBundleDecryptor
{
    private readonly byte m_Key;

    public XorBundleDecryptor(byte key)
    {
        m_Key = key;
    }

    public bool TryDecrypt(string bundleName, byte[] cipher, out byte[] plain, out string error)
    {
        if (cipher == null || cipher.Length == 0)
        {
            plain = null;
            error = "密文为空";
            return false;
        }

        plain = new byte[cipher.Length];
        for (int i = 0; i < cipher.Length; i++)
        {
            plain[i] = (byte)(cipher[i] ^ m_Key);
        }

        error = string.Empty;
        return true;
    }
}
```

挂到沙盒来源：

```csharp
var sandbox = new SandboxFileAccess(
    FileRootResolver.ResolveSandboxRoot("core"), "core");
sandbox.SetDecryptor(new XorBundleDecryptor(0x5A));
```

注意：`SandboxFileAccess` 的解密器作用于它的所有 `ReadAllBytes` / `OpenRead`。如果沙盒里同时存放清单文件，用这个来源读清单会先走包体解密，导致失败。清单应使用独立的 `IManifestDecryptor` 和单独的只读来源处理。

只读来源没有解密挂载点。要解密离线包体，写一个装饰器：

```csharp
using System.Collections.Generic;
using System.IO;
using NextAsset.FileAccess;

public sealed class DecryptingFileAccess : IFileAccess
{
    private readonly IFileAccess m_Inner;
    private readonly IBundleDecryptor m_Decryptor;

    public DecryptingFileAccess(IFileAccess inner, IBundleDecryptor decryptor)
    {
        m_Inner = inner;
        m_Decryptor = decryptor;
    }

    public bool Exists(string path) => m_Inner.Exists(path);

    public FileAccessResult<byte[]> ReadAllBytes(string path)
    {
        FileAccessResult<byte[]> raw = m_Inner.ReadAllBytes(path);
        if (!raw.Success)
        {
            return raw;
        }

        return m_Decryptor.TryDecrypt(path, raw.Value, out byte[] plain, out string error)
            ? FileAccessResult<byte[]>.Ok(plain)
            : FileAccessResult<byte[]>.Fail("包解密失败: " + error);
    }

    public FileAccessResult<Stream> OpenRead(string path)
    {
        FileAccessResult<byte[]> raw = ReadAllBytes(path);
        return raw.Success
            ? FileAccessResult<Stream>.Ok(new MemoryStream(raw.Value, writable: false))
            : FileAccessResult<Stream>.Fail(raw.Error);
    }

    public FileAccessResult WriteAllBytes(string path, byte[] data) => m_Inner.WriteAllBytes(path, data);
    public FileAccessResult Delete(string path) => m_Inner.Delete(path);
    public IReadOnlyList<string> ListFiles(string path) => m_Inner.ListFiles(path);
    public FileAccessResult<long> GetSize(string path) => m_Inner.GetSize(path);
}
```

装配：

```csharp
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Utility;

var builtin = new BuiltinFileAccess(FileRootResolver.ResolveBuiltinRoot("core"));
var readOnly = new DecryptingFileAccess(builtin, new XorBundleDecryptor(0x5A));

var package = NextAssetSystem.CreatePackage(
    "core", EPackageMode.Offline, manifest, readOnly, null, null, LoadingSettings.Default);
```

两个挂载点传给解密器的第一个参数不同：`SandboxFileAccess` 传构造时的 `packageName`；本节的 `DecryptingFileAccess` 传 `path`，而加载链路上的 `path` 是包体文件名（`BundleLoader.FileName`）。实现解密器时不要假设这个参数一定是单个包体文件名。

## 9. 平台桥接

命名空间：`NextAsset.FileAccess` 定义接口，`NextAsset.Platforms` 提供选择器与平台实现。

### 9.1 `IPlatformBridge`

```csharp
public interface IPlatformBridge
{
    bool Exists(string path);
    bool TryReadAllBytes(string path, out byte[] data, out string error);
    bool TryWriteAllBytes(string path, byte[] data, out string error);
    bool TryDelete(string path, out string error);
    bool TryListFiles(string path, out string[] files, out string error);
    bool TryGetSize(string path, out long size, out string error);
    bool TryStartRequest(string url, out string requestId, out string error);
    bool TryGetRequestProgress(string requestId, out float progress, out string error);
    bool TryCancelRequest(string requestId, out string error);
}
```

文件能力由 `PlatformFileAccess` 转成 `IFileAccess` 的七方法语义。请求能力目前没有接到下载链路，下载只认 `IDownloadBackend`。

`UnavailablePlatformBridge`：未启用任何平台宏时的默认实现，所有能力返回失败，错误常量 `UnavailablePlatformBridge.UnavailableError`（`平台桥接未启用，能力不可用`）。

### 9.2 选择器

```csharp
public enum EPlatformBridgeKind { Unavailable = 0, Wechat = 1, Douyin = 2, WebGL = 3 }

public static class PlatformBridgeSelector
{
    public static IPlatformBridge Select();
    public static EPlatformBridgeKind SelectedKind { get; }
    public static void Reset();
}
```

- 结果在首次选择时缓存；重复调用返回同一实例。
- `Reset()` 清缓存，供测试或运行时环境变化后重新选择。
- 编辑器下恒为 `Unavailable`，即使当前构建目标是 WebGL。

### 9.3 内置桥接行为

| 桥接 | 文件读写 | 请求 | 备注 |
|---|---|---|---|
| 微信 `WechatPlatformBridge` | 支持；根目录是 `Application.persistentDataPath`，拒绝越界 | 支持 | 请求前缀 `wechat` |
| 抖音 `DouyinPlatformBridge` | 同上 | 支持 | 请求前缀 `douyin` |
| WebGL `WebGLPlatformBridge` | 读取只来自浏览器内存缓存；写入与删除失败 | 支持 | 包体不落盘 |

WebGL 的 `TryWriteAllBytes` 恒失败，因此它的 `PlatformFileAccess` 不能作为下载落盘目标。当前实现里，WebGL 的在线下载需要自定义 `IDownloadBackend` 与自定义 `IFileAccess`，或依赖浏览器缓存，不能直接用 `DownloaderOperation` 写平台来源。

### 9.4 自定义桥接

```csharp
using System;
using System.IO;
using NextAsset.FileAccess;

public sealed class StreamingAssetsBridge : IPlatformBridge
{
    private readonly string m_Root;

    public StreamingAssetsBridge(string root)
    {
        m_Root = root;
    }

    public bool Exists(string path)
    {
        return File.Exists(Combine(path));
    }

    public bool TryReadAllBytes(string path, out byte[] data, out string error)
    {
        try
        {
            data = File.ReadAllBytes(Combine(path));
            error = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            data = null;
            error = exception.Message;
            return false;
        }
    }

    public bool TryWriteAllBytes(string path, byte[] data, out string error)
    {
        try
        {
            string full = Combine(path);
            string directory = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllBytes(full, data);
            error = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }
    }

    public bool TryDelete(string path, out string error)
    {
        try
        {
            File.Delete(Combine(path));
            error = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }
    }

    public bool TryListFiles(string path, out string[] files, out string error)
    {
        try
        {
            string directory = Combine(path);
            files = Directory.Exists(directory) ? Directory.GetFiles(directory) : Array.Empty<string>();
            error = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            files = null;
            error = exception.Message;
            return false;
        }
    }

    public bool TryGetSize(string path, out long size, out string error)
    {
        try
        {
            size = new FileInfo(Combine(path)).Length;
            error = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            size = 0L;
            error = exception.Message;
            return false;
        }
    }

    // 本桥接只提供文件能力；需要网络请求时再接 IDownloadBackend。
    public bool TryStartRequest(string url, out string requestId, out string error)
    {
        requestId = null;
        error = "该桥接不提供网络请求";
        return false;
    }

    public bool TryGetRequestProgress(string requestId, out float progress, out string error)
    {
        progress = 0f;
        error = "该桥接不提供网络请求";
        return false;
    }

    public bool TryCancelRequest(string requestId, out string error)
    {
        error = "该桥接不提供网络请求";
        return false;
    }

    private string Combine(string path)
    {
        return Path.Combine(m_Root, path ?? string.Empty);
    }
}
```

装配时直接传给 `FileAccessFactory.Create`，或包一层 `PlatformFileAccess`。

## 10. 工具与诊断

命名空间：`NextAsset.Utility`（除 `PathUtility`、`CRC32` 外都在这里）。

### 10.1 `BufferWriter` / `BufferReader`

固定小端序；字符串与数组都带 `int32` 长度前缀。

`BufferWriter`：

| 成员 | 说明 |
|---|---|
| `Length` | 已写字节数 |
| `ToArray()` | 取出副本 |
| `Reset()` | 清空，复用缓冲 |
| `WriteInt8` / `WriteUInt8` / `WriteInt16` / `WriteUInt16` / `WriteInt32` / `WriteUInt32` / `WriteInt64` / `WriteUInt64` | 定长整数 |
| `WriteString(string)` | UTF-8，长度前缀 |
| `WriteBytes(byte[])` | 长度前缀字节数组 |
| `WriteInt32Array(int[])` | 长度前缀整数数组 |

`BufferReader`：

| 成员 | 说明 |
|---|---|
| `BufferReader(byte[] data)` / `BufferReader(byte[] data, int offset, int count)` | 构造 |
| `Position` / `Remaining` | 游标与剩余字节 |
| `Error` | 最近一次失败原因；成功后清空 |
| `TryReadInt8` / `TryReadUInt8` / `TryReadInt16` / `TryReadUInt16` / `TryReadInt32` / `TryReadUInt32` / `TryReadInt64` / `TryReadUInt64` | 定长整数 |
| `TryReadString(out string)` | 长度前缀字符串 |
| `TryReadBytes(out byte[])` | 长度前缀字节数组 |
| `TryReadInt32Array(out int[])` | 长度前缀整数数组 |

读写往返示例：

```csharp
using NextAsset.Utility;
using UnityEngine;

var writer = new BufferWriter();
writer.WriteInt32(42);
writer.WriteString("core");
writer.WriteBytes(new byte[] { 1, 2, 3 });
writer.WriteInt32Array(new[] { 7, 8 });

byte[] bytes = writer.ToArray();

var reader = new BufferReader(bytes);
reader.TryReadInt32(out int number);
reader.TryReadString(out string name);
reader.TryReadBytes(out byte[] payload);
reader.TryReadInt32Array(out int[] indices);

Debug.Log($"{number} {name} {payload.Length} {indices.Length}");   // 42 core 3 2
```

越界或长度不足时 `TryRead*` 返回 `false`，`Error` 给出原因；失败后应停止继续读，不要假设游标位置。

### 10.2 `CRC32`

```csharp
public static uint Compute(byte[] data);
public static uint Compute(byte[] data, int offset, int count);
public static uint Update(uint crc, byte[] data, int offset, int count);
```

标准多项式 `0xEDB88320`，查表实现。空序列返回 0。分段链式结果与一次计算一致：

```csharp
uint a = CRC32.Compute(bytes, 0, 100);
uint b = CRC32.Update(a, bytes, 100, bytes.Length - 100);
// b == CRC32.Compute(bytes)
```

### 10.3 `PathUtility`

```csharp
public static string Normalize(string path);
```

- 分隔符统一为 `/`。
- 折叠 `.` 与 `..`。
- 不改变大小写。

### 10.4 `NextLogger`

```csharp
public NextLogger(string module, ELogLevel minLevel, Action<ELogLevel, string> sink = null);

public bool IsEnabled(ELogLevel level);
public void Debug(string message);
public void Info(string message);
public void Warning(string message);
public void Error(string message);
```

输出格式：`[模块][级别] 消息`。未提供 `sink` 时按级别输出到 Unity 控制台（`Debug.Log` / `LogWarning` / `LogError`）。低于最低级别的调用不产生输出。

```csharp
var logger = new NextLogger("Patch", ELogLevel.Info, (level, line) => Debug.Log(line));
logger.Debug("不会输出");
logger.Info("开始更新");
logger.Error("失败原因");
```

`NextAssetSettings.LogLevel` 当前不会自动传给任何 logger；需要时显式读取并传入。

### 10.5 `NextAssetSettings`

见 5.6.1。它同时是 `LoadingSettings.RuntimeSettings` 与 `AsyncOperationSystem.Settings` 的默认来源。

## 11. 编辑器工具链

命名空间：`NextAsset.Editor.Build`、`NextAsset.Editor.Collector`、`NextAsset.Editor`（窗口）、`NextAsset.Editor.Simulate`。

### 11.1 入口

菜单：

| 菜单 | 窗口/资产 |
|---|---|
| `NextAsset/Collector Window` | 收集配置窗口 |
| `NextAsset/Builder Window` | 构建窗口 |
| `NextAsset/Reporter Window` | 构建报告窗口 |
| `NextAsset/补丁包对比` | 补丁包对比窗口：选新旧两份交付目录，列出新增/变更/移除的包体与热更下载量 |

创建资产：

| 菜单 | 资产 |
|---|---|
| `Assets > Create > NextAsset > Collector Config` | `CollectorConfig` |
| `Assets > Create > NextAsset > Build Settings` | `BuildSettings` |

工程只使用一份构建设置资产。`BuildSettingsUtility.Find()` 取第一份；不存在时 `FindOrCreate()` 在 `Assets/NextAssetBuildSettings.asset` 创建。打开窗口不会创建资产，只有点击「创建」或执行批处理才会写盘。

### 11.2 第一次配置

1. 打开 `NextAsset/Collector Window`，点「新建配置」，得到一份 `CollectorConfig`。
2. 在收集包里设置包名（默认 `core`）。包名同时是构建产物前缀和运行期包名。
3. 点「添加收集组」，配置收集路径、打包策略、寻址规则、忽略规则与标签。
4. 点「收集预览」确认资源数、包数与失败原因。
5. 点「保存」把配置写盘。
6. 点「设为构建配置」，把它挂到 `BuildSettings.CollectorConfig`（没有设置资产时会创建一份）。
7. 打开 `NextAsset/Builder Window`，确认包名、版本、管线、输出目录。
8. 点「构建」。需要离线首包时把「首包拷贝」设为 `ClearAndCopyAll`。

收集预览只读取 `AssetDatabase`，不写包体或清单。它使用默认 `CollectorContext`，不读取 Builder Window 里的依赖缓存与「共享资源独立成包」开关；最终结论以构建结果为准。

### 11.3 收集组字段

`CollectGroup`（`[Serializable]`）：

| 字段 | 默认 | 说明 |
|---|---|---|
| `Name` | `group` | 组名；`WholeFolder` 策略下直接作为包名 |
| `Description` | 空 | 备注 |
| `Enabled` | `true` | 关闭后跳过该组 |
| `CollectPath` | `Assets` | 目录或通配模式，如 `Assets/Art`、`Assets/Art/*.png` |
| `PackStrategy` | `WholeFolder` | 打包策略 |
| `AddressRule` | `PathWithoutExtension` | 寻址规则 |
| `AddressPrefix` | 空 | `PrefixRewrite` 使用 |
| `MappingFilePath` | 空 | `ExplicitMapping` 使用；工程相对或绝对路径 |
| `IgnorePatterns` | 空数组 | 忽略规则；窗口里逗号分隔 |
| `Tags` | 空数组 | 组标签；窗口里逗号分隔 |

`CollectorPackage`：

| 字段 | 默认 | 说明 |
|---|---|---|
| `Name` | `core` | 收集包名，同时是构建/运行期包名 |
| `Description` | 空 | 备注 |
| `Enabled` | `true` | 批处理 `-nextAssetPackage all` 只构建启用的包 |
| `Groups` | 空列表 | 该包的收集组 |

`CollectorConfig`：

| 成员 | 说明 |
|---|---|
| `Packages` | 全部收集包；旧资产首次访问时迁移成一个默认包 |
| `FirstPackage` | 首个收集包 |
| `Groups` | 首个收集包的组（兼容旧调用点） |
| `CriticalTag` | 关键资源标签，默认 `critical` |
| `CriticalBudgetThreshold` | 关键资源体积占比阈值，默认 `0.5` |
| `FindPackage(string)` | 按包名查找 |
| `AddPackage(string)` | 新增；重名返回 `null` |
| `RemovePackageAt(int)` | 至少保留一个包 |
| `MovePackage(int, int)` | 调整顺序 |
| `AddGroup(string)` / `AddGroup(CollectorPackage, string)` | 追加组 |
| `AddGroup(CollectGroup)` / `AddGroup(CollectorPackage, CollectGroup)` | 追加已配置组 |
| `RemoveGroupAt(int)` / `RemoveGroupAt(CollectorPackage, int)` | 删除组 |
| `MoveGroup(int, int)` / `MoveGroup(CollectorPackage, int, int)` | 调整组顺序 |

### 11.4 打包策略与寻址规则

`EBundlePackStrategy`：

| 值 | 包名 | 行为 |
|---|---|---|
| `WholeFolder` | 组名 | 整个组一个包 |
| `PerAsset` | 资源相对路径，`/` 替换为 `_`，保留扩展名 | 每个资源一个包 |
| `MergeByTopLevelFolder` | 相对收集根目录的第一级目录名 | 按一级目录合并 |

分包后会再做两件事：

- 场景与普通资源不能共存于同一个包：场景被挪到独立的 `<包名>_scenes` 包。
- 共享资源按 11.5.4 的规则合并或独立成包。

`EAddressRule`：

| 值 | 规则 |
|---|---|
| `PathWithoutExtension` | 去扩展名相对路径，小写 |
| `PrefixRewrite` | 把收集根替换成 `AddressPrefix`，再去扩展名、小写 |
| `ExplicitMapping` | 按映射文件；每行 `资源路径=寻址键`，空行与 `#` 开头忽略 |
| `AddressByFileName` | 取路径最后一段，去扩展名、小写 |

依赖闭包里没有独立规则的资源统一用 `AddressRules.FullPathAddress`：完整工程路径、保留扩展名、小写。这条规则避免同目录同名的 `.mat` 与 `.tif` 冲突。

`CollectorRule` 辅助方法：

| 方法 | 说明 |
|---|---|
| `GetCollectRoot(string folderOrPattern)` | 无通配时为自身；有通配时取首个通配符前的目录 |
| `GetTopLevelFolder(string assetPath, string collectRoot)` | 相对收集根的第一级目录 |
| `IsValidBundleName(string)` | 非空单段名，不含 `/`、`\`、`..` |
| `MatchesPattern(string path, string pattern)` | `*`、`**`、`?` 通配；模式不含 `/` 时匹配文件名，含 `/` 时匹配完整路径 |
| `BuildAddressRules(CollectGroup, CollectorContext, out string error)` | 按组配置构造 `AddressRules`；显式映射文件缺失返回 `null` 与错误 |

### 11.5 收集 API

#### 11.5.1 `CollectorRunner.Run`

```csharp
public static CollectResult Run(
    CollectorConfig config,
    CollectorContext context,
    string packageName = null);
```

不传 `packageName` 时使用首个收集包。

`CollectorContext`：

| 属性 | 说明 |
|---|---|
| `Source` | `ICollectorAssetSource`，资源枚举与依赖查询 |
| `MappingFileLoader` | `Func<string, IReadOnlyDictionary<string,string>>`，显式映射文件加载 |
| `EnableAssetPathValidation` | 是否检查 Unicode 格式控制字符，默认 `true` |
| `PackSharedAssetsAlone` | 共享资源是否独立成包，默认 `false` |

完整示例：

```csharp
#if UNITY_EDITOR
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;

public static class CollectorDemo
{
    public static CollectResult RunCollector(CollectorConfig config, string packageName)
    {
        var context = new CollectorContext
        {
            Source = new AssetDatabaseCollectorSource(BuildPaths.ProjectRoot),
            MappingFileLoader = path => CollectorMappingFile.Load(BuildPaths.ProjectRoot, path),
            EnableAssetPathValidation = true,
            PackSharedAssetsAlone = false,
        };

        CollectResult result = CollectorRunner.Run(config, context, packageName);
        if (!result.Success)
        {
            UnityEngine.Debug.LogError(result.Failure + ": " + result.ErrorMessage);
        }

        return result;
    }
}
#endif
```

#### 11.5.2 `CollectResult`

| 成员 | 说明 |
|---|---|
| `Success` / `Failure` / `ErrorMessage` | 结论与失败原因 |
| `Assets` | 收集到的全部资源路径，排序后 |
| `OutOfScopeAssets` | 依赖闭包里但不在收集根下的资源 |
| `CyclicAssets` | 循环依赖参与者 |
| `ConflictingAddresses` | 冲突的寻址键 |
| `SharedAssets` | 被多个包共同依赖的资源 |
| `Bundles` | 包划分；`CollectedBundle` 有 `BundleName`、`AssetPaths`、`Tags` |
| `AddressByPath` | 资源路径 -> 寻址键 |
| `DependenciesByPath` | 资源路径 -> 直接依赖 |
| `TagsByPath` | 资源路径 -> 标签 |
| `GetOrAddBundle(bundleName, tags)` | 取或新建包划分，合并标签 |

`ECollectFailure`：`None`、`EmptyGroup`、`CyclicDependency`、`AddressConflict`、`MissingMappingFile`、`InvalidGroup`、`InvalidBundleName`、`InvalidAssetPath`。

失败是短路的：遇到第一个失败就返回，不继续处理后续组。

#### 11.5.3 资源来源与过滤

`ICollectorAssetSource`：

```csharp
IReadOnlyList<string> FindAssets(string folderOrPattern);
IReadOnlyList<string> GetDependencies(string assetPath);
bool Exists(string assetPath);
long GetFileSize(string assetPath);
long GetLastWriteTimeUtcTicks(string assetPath);
```

`AssetDatabaseCollectorSource(string projectRoot, AssetDependencyDatabase dependencyDatabase = null)` 是默认实现：

- 枚举与依赖都会过滤 `CollectorAssetFilter` 判定不可打包的资源。
- 传依赖缓存库时优先命中缓存；缓存只影响速度，不影响结果。

`AssetPathValidator.FindInvalid(IEnumerable<string>)` 检查 Unicode 格式控制字符（零宽空格、方向覆盖等），返回非法路径列表；`TryFindFormatCharacter(string, out string)` 检查单条路径。`CollectorRunner` 在 `EnableAssetPathValidation = true` 时调用它。

`AssetDependencyDatabase` 是收集加速用的依赖缓存：

| 成员 | 说明 |
|---|---|
| `Load(string filePath)` | 从磁盘读取；缺失或版本不符时以空库启动 |
| `Save()` | 有变化时写回 |
| `GetDependencies(string assetPath, Func<string,string> keyOf, Func<string,IReadOnlyList<string>> resolve)` | 命中即返回缓存，否则回源并写入 |
| `ComputeKey(string assetPath, string target, string importerVersion)` | 由路径与磁盘状态算缓存键 |
| `HitCount` / `MissCount` | 命中与未命中计数 |

它只影响收集速度，不影响收集结果。`BuildSettings.UseAssetDependencyDB` 打开时由 `CreateParameters()` 自动加载。

`CollectorAssetFilter`：

- `IgnoredExtensions`：空扩展名、`.cs`、`.js`、`.boo`、`.dll`、`.so`、`.a`、`.meta`、`.cginc`、`.hlsl`、`.asmdef`、`.asmref`、`.rsp`。
- `IsIgnoredExtension(path)`：另外把以 `.` 开头的隐藏文件判为不可打包。
- `IsPackableAsset(path)`：必须在 `Assets/` 或 `Packages/` 下、不是文件夹、主资源类型不是 `DefaultAsset`。
- `IsPackableMainAsset(path)`：排除 `LightingDataAsset` 与 `LightmapParameters`。

`DependencyCollector.Expand(ICollectorAssetSource, IReadOnlyList<string> roots)` 返回 `DependencyClosure`：`Assets`、`OutOfScopeAssets`、`Cycle`、`Success`。有环时 `Success = false`。

`BundlePackStrategies.Pack(strategy, groupName, collectRoot, assetPaths, tags)` 可单独调用做分包预演。

#### 11.5.4 共享资源规则

`CollectorRunner` 在分包后调用 `ConsolidateSharedAssets`：

- 默认：共享资源按包名排序，只保留在第一个包里，其他包通过依赖下标引用。
- `PackSharedAssetsAlone = true`：共享资源从各包移除，新建 `share_<文件名去扩展名>` 独立包；名字非法时退回「保留在第一个包」。
- 被清空的包会被删除，避免产出零长度包体。

标签沿依赖传播：主资源的标签先落到它所在的包，再落到它依赖的包。这样「按标签拷贝首包」能命中被依赖的共享包。

### 11.6 `BuildSettings`

`BuildSettings` 是 `ScriptableObject`，`[CreateAssetMenu(menuName = "NextAsset/Build Settings")]`。

| 属性 | 默认 | 说明 |
|---|---|---|
| `CollectorConfig` | 空 | 收集配置资产 |
| `PackageName` | `core` | 同时是收集包名；空串回落默认 |
| `PackageVersion` | `1.0.0` | 产物目录名与文件名的一部分 |
| `OutputDirectory` | 空 | 包根目录；空时用 `Bundles/<平台>/<包名>` |
| `PipelineName` | `ScriptableBundle` | `ScriptableBundle`（默认）/ `AssetBundle` / `EditorSimulate` |
| `Note` | 空 | 只写进构建报告 |
| `Compression` | `LZ4` | `LZ4` / `LZMA` / `Uncompressed` |
| `FileNameStyle` | `HashName` | 包体命名样式；越界值回落 `HashName` |
| `CleanOutput` | `true` | 构建前清空本次交付目录 |
| `ClearBuildCache` | `false` | 连同 `OutputCache` 一起清空；关闭时增量构建 |
| `BundledCopyOption` | `None` | 首包拷贝选项 |
| `BundledCopyTags` | 空 | 按标签拷贝时的分号分隔标签 |
| `BundleEncryptorName` | `None` | 包体加密器类型名 |
| `ManifestEncryptorName` | `None` | 清单加密器类型名 |
| `PackSharedAssetsAlone` | `false` | 共享资源是否独立成包 |
| `UseAssetDependencyDB` | `false` | 是否用依赖缓存库加速收集 |
| `VerifyBuildResult` | `true` | 是否校验引擎产物与计划包集合一致 |
| `EnableAssetPathValidation` | `true` | 是否检查资源路径里的 Unicode 格式控制字符 |

派生成员与方法：

| 成员 | 说明 |
|---|---|
| `CopyToStreamingAssets` | `BundledCopyOption != None` |
| `ResolveOutputDirectory()` | 显式目录解析为绝对路径；空时按当前 `EditorUserBuildSettings.activeBuildTarget` 与包名计算 |
| `ResolveStreamingAssetsDirectory()` | `Assets/StreamingAssets/NextAsset/<包名>` |
| `CreateParameters()` | 组装 `BuildParameters`；需要时加载依赖缓存库、创建加密器 |

`BuildSettingsUtility`：

| 成员 | 说明 |
|---|---|
| `DefaultAssetPath = "Assets/NextAssetBuildSettings.asset"` | 默认路径 |
| `FindAll()` | 找全部设置资产 |
| `Find()` | 取第一份，没有返回 `null` |
| `FindOrCreate()` | 取或创建；只在显式操作时调用 |

### 11.7 首包拷贝

`EBundledCopyOption`（数值与 YooAsset 一致）：

| 值 | 数值 | 行为 |
|---|---|---|
| `None` | 0 | 不拷贝 |
| `ClearAndCopyAll` | 1 | 清空内置目录，拷贝全部包体 |
| `ClearAndCopyByTags` | 2 | 清空内置目录，只拷贝命中标签的包体 |
| `OnlyCopyAll` | 3 | 不清空，拷贝全部包体 |
| `OnlyCopyByTags` | 4 | 不清空，只拷贝命中标签的包体 |

`BundledCopyOptions`：

```csharp
bool ShouldClear(EBundledCopyOption option);
bool IsByTags(EBundledCopyOption option);
string[] ParseTags(string copyParams);              // 分号分隔，去空项
bool HasAnyTag(string[] bundleTags, string[] wanted);
```

拷贝内容：清单二进制、包哈希、版本记录与包体。可读 JSON 清单、构建报告、冗余报告与关键预算报告不拷贝。

按标签拷贝时标签不能为空，否则构建失败：`按标签拷贝首包时必须填写标签`。

### 11.8 Builder Window

`NextAsset/Builder Window`：

- 顶部选择设置资产；没有时提供「创建默认构建设置资产」。
- 设置区：收集配置、收集包下拉、包名、包版本、包备注、构建管线、输出目录（默认/选择）、压缩方式、包体命名、构建前清空输出、清空构建缓存、首包拷贝与拷贝标签、校验构建结果、依赖缓存库、共享资源独立成包、包体加密、清单加密。
- 路径提示：包根目录、内置目录（勾选拷贝时）。
- 操作：构建、收集预览、清理、打开输出目录、打开内置目录、打开报告。
- 结果区：构建结论、阶段耗时、产物路径、日志。

构建是同步的，用编辑器进度条推进。构建期间会改动产物的按钮禁用。

输出目录必须在工程内。`BuildPaths.IsSafeToClean` 拒绝工程根、受保护顶层目录（`Assets`、`Packages`、`ProjectSettings`、`Library`、`Temp`、`Logs`、`Obj`、`UserSettings`、`Tools`、`.git`、`.mozi`），唯一例外是 `Assets/StreamingAssets/NextAsset/<包名>`。

### 11.9 Reporter Window

`NextAsset/Reporter Window`：

- 工具栏：「载入最新」「导入…」、四个视图、搜索框、清空。
- 视图：概览、资源包、资源、冗余。
- 资源列表最多显示 500 行；超出时提示用搜索缩小范围。
- `ReporterWindow.OpenWith(reportPath)` 可以被其他窗口或脚本调用。

载入最新会在工程 `Bundles/` 下按修改时间取最新一份 `*.report`；导入用于选择任意 `<包名>_<版本>.report`。

### 11.10 构建管线与产物

#### 11.10.1 `AssetBundle` 管线

`AssetBundleBuildPipeline` 的阶段：

| 阶段 | 行为 |
|---|---|
| 收集 | `CollectorRunner.Run`；失败时保留上一次构建输出 |
| 清理 | `ClearBuildCache` 清整个包根；否则按 `CleanOutput` 只清 `<包根>/<版本>` |
| 打包 | `BuildPipelineRunner.Run` + `AssetBundlePayloadWriter` 写进 `<包根>/OutputCache` |
| 交付 | 按命名样式改名，搬进 `<包根>/<版本>` |
| 清单 | 写清单二进制、可读 JSON、模拟清单、版本记录、包哈希 |
| 报告 | 写冗余报告与关键预算报告 |
| 首包拷贝 | 按拷贝选项写内置只读根 |

前置失败条件：

- 正在构建播放器：`正在构建播放器，不能同时构建资源包`。
- 目标平台为 `NoTarget`：`未选择目标平台`。
- 有未保存场景：`存在未保存的场景，请先保存后再构建`。
- 收集失败、输出目录为空、包版本为空、打包失败、清单回读失败、按标签拷贝但标签为空。

#### 11.10.2 `ScriptableBundle` 管线（默认）

`ScriptableBundle` 与 `AssetBundle` 共用 `AssetBundleBuildPipeline` 的全部阶段与前置失败条件，只在构造时注入不同的写出口：`BuildPipelineRunner` 调 `ScriptableBundlePayloadWriter`，即可脚本化构建管线 `ContentPipeline.BuildAssetBundles`（`DefaultBuildTasks.Preset.AssetBundleCompatible`）。

- `ClearBuildCache` 打开时写出口收到 `forceRebuild`：先 `BuildCache.PurgeCache(false)` 再构建；关闭时引擎缓存命中。
- 不产出 `.manifest` 边车，交付目录布局、清单与报告与 11.10.1 相同。

#### 11.10.3 `EditorSimulate` 管线

`EditorSimulateBuildPipeline` 只做两件事：

1. 收集。
2. 生成编辑器模拟清单，写入时间戳缓存。

不产生包体，不写交付目录，不写构建报告。`BuildResult.SimulateManifestPath` 指向缓存文件：

```text
Library/NextAsset/SimulateManifest/<包名>.nasim
```

缓存命中时直接复用；资源时间戳全部一致才算命中，空时间戳集合视为失效。

#### 11.10.4 目录布局

```text
<包根>/                                 默认 Bundles/<平台>/<包名>
├── OutputCache/                        引擎中间产物，增量构建复用
└── <版本>/
    ├── <包名>_<版本>.bytes              清单二进制（尾部 CRC32）
    ├── <包名>_<版本>.json               可读清单
    ├── <包名>_<版本>.hash               清单载荷（不含尾部 CRC32）的 CRC32
    ├── <包名>.version                   当前版本号
    ├── <包名>_<版本>.simulate.bytes     编辑器模拟清单
    ├── <包名>_<版本>.redundancy.txt     冗余报告
    ├── <包名>_<版本>.critical-budget.txt 关键资源体积报告
    ├── <包名>_<版本>.report             构建报告（JSON，BuildRunner 写出）
    └── <包体文件>                       文件名由命名样式决定
```

内置目录（勾选拷贝时）：

```text
Assets/StreamingAssets/NextAsset/<包名>/
├── <包名>.version
├── <包名>_<版本>.bytes
├── <包名>_<版本>.hash
└── <包体文件>
```

远端目录（`RemoteService.BaseUrl` 指向这里）：

```text
<基础地址>/
├── <包名>.version
├── <包名>_<版本>.bytes
├── <包名>_<版本>.hash
└── <包体文件>
```

`RemoteService` 只拼这三个层级：版本、清单、包体。可读 JSON、构建报告与两份文本报告不需要上传。

#### 11.10.5 `BuildPaths`

| 成员 | 说明 |
|---|---|
| `OutputRootName = "Bundles"` | 默认输出根目录名 |
| `PipelineOutputFolderName = "OutputCache"` | 中间产物目录名 |
| `ProjectRoot` | `Application.dataPath` 的父目录 |
| `GetDefaultOutputDirectory(BuildTarget, string)` | `<工程>/Bundles/<平台>/<包名>` |
| `GetPipelineOutputDirectory(string packageRoot)` | `<包根>/OutputCache` |
| `GetPackageOutputDirectory(string packageRoot, string version)` | `<包根>/<版本>` |
| `ResolveProjectPath(string)` | 相对路径转绝对；空串返回工程根 |
| `GetStreamingAssetsDirectory(string packageName)` | 内置只读根 |
| `GetDependencyDatabasePath()` | `Library/NextAsset/AssetDependencyDB.bin` |
| `GetSimulateCacheDirectory()` | `Library/NextAsset/SimulateManifest` |
| `ToProjectRelative(string)` | 工程内路径转相对（正斜杠）；工程外返回空串 |
| `IsSafeToClean(string)` | 删除安全边界判定 |
| `DeleteDirectory(string)` | 不在安全边界内时抛 `InvalidOperationException` |
| `CopyRuntimeArtifacts(...)` | 把运行期产物拍平拷贝到内置根 |

### 11.11 代码内构建

#### 11.11.1 `BuildParameters`

| 属性 | 默认 | 说明 |
|---|---|---|
| `Config` | 空 | `CollectorConfig` |
| `Context` | 空 | `CollectorContext` |
| `PackageName` | `core` | 包名 |
| `PackageVersion` | `1.0.0` | 版本 |
| `PackageNote` | 空 | 只进报告 |
| `OutputDirectory` | 空 | 包根目录 |
| `BuildTarget` | `NoTarget` | 目标平台 |
| `Compression` | `LZ4` | 压缩 |
| `FileNameStyle` | `HashName` | 包体命名；内容哈希参与文件名，增量下载据此判定 |
| `CleanOutput` | `true` | 清交付目录 |
| `ClearBuildCache` | `false` | 清中间产物 |
| `BundledCopyOption` | `None` | 首包拷贝 |
| `BundledCopyTags` | 空 | 拷贝标签 |
| `VerifyBuildResult` | `true` | 校验产物 |
| `EnableAssetPathValidation` | `true` | 路径校验 |
| `PackSharedAssetsAlone` | `false` | 共享资源独立成包 |
| `SimulateCacheDirectory` | 空 | 模拟清单缓存目录 |
| `DependencyDatabase` | `null` | 依赖缓存库 |
| `BundleEncryptor` | `null` | 包体加密器 |
| `ManifestEncryptor` | `null` | 清单加密器 |

派生：`CopyToStreamingAssets`、`GetAssetSize(string assetPath)`。

#### 11.11.2 `BuildResult` 与 `BuildStage`

`BuildResult`：

| 成员 | 说明 |
|---|---|
| `Success` / `ErrorMessage` | 结论 |
| `Collect` | 收集结果 |
| `Bundles` | `List<BundleArtifact>` |
| `Stages` | `List<BuildStage>` |
| `OutputDirectory` | `<包根>/<版本>` |
| `PackageRootDirectory` | 包根 |
| `ManifestPath` / `ManifestJsonPath` / `SimulateManifestPath` / `ReportPath` | 产物路径 |
| `StreamingAssetsDirectory` | 内置目录 |
| `Manifest` / `SimulateManifest` / `Report` | 对象 |
| `TotalBundleBytes` / `TotalSeconds` | 汇总 |
| `AddStage(name, Stopwatch, note)` | 记录阶段 |
| `BuildResult.Fail(message, result = null)` | 构造失败结论 |

`BuildStage`：`Name`、`Seconds`、`Note`。

#### 11.11.3 `BuildRunner`

```csharp
public static BuildResult Run(BuildParameters parameters, string pipelineName, IBuildProgress progress = null);
public static List<string> Clean(BuildParameters parameters);
```

`Run`：

- 校验参数与管线名。
- 调管线；成功后生成 `BuildReport` 并写到 `<OutputDirectory>/<包名>_<版本>.report`。
- 保存依赖缓存库。
- 管线抛异常时返回 `构建异常: ...`。

`Clean` 删除：

```csharp
List<string> removed = BuildRunner.Clean(parameters);
```


- `OutputDirectory`（包根），前提是通过 `IsSafeToClean`。
- 内置目录。
- 模拟清单缓存文件。

返回被删除路径的工程相对路径列表。

`IBuildProgress`：

```csharp
void Stage(string stageName, string detail);
void Progress(float progress, string info);
```

#### 11.11.4 完整示例

```csharp
#if UNITY_EDITOR
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using UnityEditor;

public static class BuildScript
{
    public static BuildResult BuildCore()
    {
        BuildSettings settings = BuildSettingsUtility.FindOrCreate();

        BuildParameters parameters = settings.CreateParameters();
        // CreateParameters 已经带上 CollectorConfig、Context、输出目录与加密器。

        BuildResult result = BuildRunner.Run(
            parameters,
            BuildPipelineCatalog.AssetBundleName);

        if (!result.Success)
        {
            UnityEngine.Debug.LogError(result.ErrorMessage);
        }

        return result;
    }
}
#endif
```

不用设置资产、完全手工组装：

```csharp
#if UNITY_EDITOR
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using UnityEditor;

public static class ManualBuildDemo
{
    public static BuildResult BuildManually(CollectorConfig config)
    {
        var parameters = new BuildParameters
        {
            Config = config,
            Context = new CollectorContext
            {
                Source = new AssetDatabaseCollectorSource(BuildPaths.ProjectRoot),
                MappingFileLoader = path => CollectorMappingFile.Load(BuildPaths.ProjectRoot, path),
            },
            PackageName = "core",
            PackageVersion = "1.1.0",
            PackageNote = "manual build",
            OutputDirectory = BuildPaths.GetDefaultOutputDirectory(
                EditorUserBuildSettings.activeBuildTarget, "core"),
            BuildTarget = EditorUserBuildSettings.activeBuildTarget,
            Compression = EBundleCompression.LZ4,
            FileNameStyle = EFileNameStyle.BundleName_HashName,
            CleanOutput = true,
            ClearBuildCache = false,
            BundledCopyOption = EBundledCopyOption.ClearAndCopyAll,
            VerifyBuildResult = true,
        };

        return BuildRunner.Run(parameters, BuildPipelineCatalog.AssetBundleName);
    }
}
#endif
```

#### 11.11.5 更底层的构建 API

`BuildPipelineRunner`：

```csharp
public BuildOutput Run(
    CollectResult collect,
    string outputDirectory,
    IBundlePayloadWriter writer);

public BuildRunResult RunFull(
    CollectorConfig config,
    CollectorContext context,
    string outputDirectory,
    IBundlePayloadWriter writer,
    NextLogger logger = null,
    string packageName = null,
    string packageVersion = "1.0.0",
    EFileNameStyle fileNameStyle = EFileNameStyle.BundleName);
```

`BuildOutput`：`Success`、`ErrorMessage`、`Bundles`。

`BundleArtifact`：

```csharp
public BundleArtifact(string bundleName, string filePath, string hash, long size);
public BundleArtifact(string bundleName, string fileName, string filePath, string hash, uint fileCrc, long size);

public string BundleName { get; }
public string FileName { get; }
public string FilePath { get; }
public string Hash { get; }
public uint FileCrc { get; }
public long Size { get; }
```

`IBundlePayloadWriter`：

```csharp
IReadOnlyList<BundleArtifact> WriteAll(
    IReadOnlyList<CollectedBundle> bundles,
    string outputDirectory);
```

`AssetBundlePayloadWriter`：

```csharp
public AssetBundlePayloadWriter(
    BuildTarget target,
    EBundleCompression compression,
    EFileNameStyle fileNameStyle = EFileNameStyle.BundleName,
    bool forceRebuild = false,
    IBundleEncryptor encryptor = null);
```

`BuildPipelineRunner.BuildRunResult`：`Collect`、`Build`、`RedundancyReportPath`、`CriticalBudgetReportPath`、`Success`、`ErrorMessage`。

`ManifestWriter`：

| 方法 | 说明 |
|---|---|
| `BuildManifest(CollectResult, BuildOutput, string packageName, string packageVersion, EFileNameStyle = HashName)` | 由收集结果与包体产物构造真机清单 |
| `BuildEditorSimulationManifest(CollectResult, string packageName, string packageVersion, EFileNameStyle = BundleName)` | 构造编辑器模拟清单；场景条目的 `AssetName` 保留工程路径 |
| `BuildSimulateManifest(CollectResult, PackageManifest)` | 构造带工程路径与标识映射的模拟清单 |
| `WriteRuntimeArtifacts(CollectResult, BuildOutput, string outputDirectory, string packageName, string packageVersion, EFileNameStyle = BundleName, IManifestEncryptor = null)` | 写清单二进制、可读 JSON、模拟清单、版本记录与包哈希 |

自定义包体写出：实现 `IBundlePayloadWriter`，再用 `BuildPipelineRunner.Run` 或 `RunFull`。`RunFull` 会额外写清单、版本、包哈希与两份报告。

### 11.12 加密器

编辑器侧接口（仅 `NextAsset.Editor`）：

```csharp
public interface IBundleEncryptor
{
    byte[] Encrypt(byte[] data);
    string DisplayName { get; }
}

public interface IManifestEncryptor
{
    byte[] Encrypt(byte[] data);
    string DisplayName { get; }
}
```

`EncryptionNone` 同时实现两者，`DisplayName = "None"`，原样返回。

`EncryptionCatalog`：

| 成员 | 说明 |
|---|---|
| `NoneName = "EncryptionNone"` | 不加密 |
| `BundleEncryptorNames` | 全部包体加密器类型名（含 None，按名称排序） |
| `ManifestEncryptorNames` | 全部清单加密器类型名 |
| `CreateBundleEncryptor(string typeName)` | 按类型名创建；空名/None 返回不加密；未知名返回 `null` |
| `CreateManifestEncryptor(string typeName)` | 同上 |

发现规则：`TypeCache.GetTypesDerivedFrom` + 非抽象 + 有公共无参构造。类型名是 `Type.Name`，不是全名。

示例：

```csharp
#if UNITY_EDITOR
using NextAsset.Editor.Build;

public sealed class XorBundleEncryptor : IBundleEncryptor
{
    private const byte Key = 0x5A;

    public string DisplayName => "Xor";

    public byte[] Encrypt(byte[] data)
    {
        var result = new byte[data.Length];
        for (int i = 0; i < data.Length; i++)
        {
            result[i] = (byte)(data[i] ^ Key);
        }

        return result;
    }
}

public sealed class XorManifestEncryptor : IManifestEncryptor
{
    private const byte Key = 0x5A;

    public string DisplayName => "Xor";

    public byte[] Encrypt(byte[] data)
    {
        var result = new byte[data.Length];
        for (int i = 0; i < data.Length; i++)
        {
            result[i] = (byte)(data[i] ^ Key);
        }

        return result;
    }
}
#endif
```

构建侧在 `BuildSettings.BundleEncryptorName` / `ManifestEncryptorName` 里选 `Xor`，运行期挂载对应的 `IBundleDecryptor` / `IManifestDecryptor`（见 6.6 与 8.7）。

清单哈希口径：`WriteRuntimeArtifacts` 先序列化（含尾部 CRC32），**在加密前**用明文载荷算 `.hash`（`ManifestHash.TryCompute`），运行期解密后按同口径比对。

不能用整份清单文件的 CRC32：`CRC32(payload ‖ crc32_le(payload))` 恒等于 `0x2144DF1C`，任何封装完好的清单都得到同一个值，那样的比对永远通过。自己写服务端工具时也要按「去掉尾部 4 字节后的载荷」算。

构建期哈希工具 `FileHashUtility`：

```csharp
string hash = FileHashUtility.ComputeContentHash(bytes);      // MD5 小写 32 位
string fileHash = FileHashUtility.ComputeContentHash(path);   // 按文件流计算
uint crc = FileHashUtility.ComputeCrc32(bytes);               // 标准 CRC32
```

清单里的 `FileHash` 与 `FileCrc` 就是这两个口径。

### 11.13 批处理与 CI

入口：

```csharp
NextAsset.Editor.Build.BuildCommand.BuildFromSettings()
```

没有设置资产时，命令行必须给 `-nextAssetConfig`，构建器会用内存里的临时设置，不往工程写资产。此时设置里的包名是默认值 `core`；若收集配置里的包名不同，再传 `-nextAssetPackage <包名>`。

参数：

| 参数 | 值 | 说明 |
|---|---|---|
| `-nextAssetConfig` | `Assets/.../CollectorConfig.asset` | 收集配置资产路径 |
| `-nextAssetOutput` | 目录 | 包根目录；相对工程根或绝对路径 |
| `-nextAssetPackage` | 包名或 `all` | 不传时用设置里的包名；`all` 构建配置里全部启用的包 |
| `-nextAssetPipeline` | `ScriptableBundle`（默认）/ `AssetBundle` / `EditorSimulate` | 不传时用设置里的管线 |
| `-nextAssetNameStyle` | `BundleName` / `HashName` / `BundleName_HashName` | 包体命名 |
| `-nextAssetCopy` | `None` / `ClearAndCopyAll` / `ClearAndCopyByTags` / `OnlyCopyAll` / `OnlyCopyByTags` | 首包拷贝 |
| `-nextAssetCopyTags` | 分号分隔 | 按标签拷贝时使用 |
| `-nextAssetNoCopy` | 无值 | 等价于 `-nextAssetCopy None` |
| `-nextAssetCompare` | 旧版本交付目录 | 只对比不构建：输出新增/变更/移除的包体与热更下载量，供发版前估算 |

示例：

```bash
UNITY=/Applications/Unity/Unity.app/Contents/MacOS/Unity

"$UNITY" \
  -batchmode -nographics \
  -projectPath "$(pwd)" \
  -executeMethod NextAsset.Editor.Build.BuildCommand.BuildFromSettings \
  -nextAssetConfig "Assets/Settings/CollectorConfig.asset" \
  -nextAssetPackage core \
  -nextAssetOutput "Bundles/CI/core" \
  -nextAssetPipeline AssetBundle \
  -nextAssetNameStyle BundleName_HashName \
  -nextAssetCopy ClearAndCopyAll \
  -logFile Logs/build.log
```

退出码：

- 成功 `0`；失败 `1`。
- 只有 `Application.isBatchMode` 为真时才调用 `EditorApplication.Exit`。
- 失败信息以 `[NextAsset] 构建失败: ...` 写进日志。

注意：

- `-nextAssetOutput` 是包根，不是最终交付目录。交付目录是 `<包根>/<版本>`。
- 用 `-nextAssetPackage all` 时不要传 `-nextAssetOutput`：所有包共用同一个值，会互相覆盖。省略时每个包用默认的 `Bundles/<平台>/<包名>`。
- 构建会读 `EditorUserBuildSettings.activeBuildTarget`，批处理前先切换平台。
- 编译错误以非零退出并在日志里以 `error CS` 出现；不要只看退出码。

CI 片段：

```bash
#!/usr/bin/env bash
set -euo pipefail

UNITY=/Applications/Unity/Unity.app/Contents/MacOS/Unity
LOG=Logs/build.log

"$UNITY" -batchmode -nographics \
  -projectPath "$(pwd)" \
  -executeMethod NextAsset.Editor.Build.BuildCommand.BuildFromSettings \
  -nextAssetConfig "Assets/Settings/CollectorConfig.asset" \
  -nextAssetPackage all \
  -nextAssetCopy ClearAndCopyAll \
  -logFile "$LOG"

if grep -q "error CS" "$LOG"; then
  echo "compile error"
  exit 1
fi
```

### 11.14 编辑器模拟

#### 11.14.1 缓存

`SimulateManifestCache`：

```csharp
public const string CacheFolderName = "NextAsset/SimulateManifest";
public static string GetCacheDirectory(string projectRoot);
public static byte[] GetOrBuild(
    string cacheDirectory,
    string bundleName,
    IReadOnlyList<string> assetPaths,
    Func<string, long> timestampProvider,
    Func<byte[]> builder,
    out bool rebuilt,
    out double elapsedSeconds);
```

缓存文件：`<缓存目录>/<包名>.nasim`。命中条件：包名一致，且全部资源时间戳与当前值一致；空时间戳集合视为失效。

`SimulateManifestCacheFormat`：

| 成员 | 说明 |
|---|---|
| `Magic = 0x4E41534D` | 魔数 |
| `FormatVersion = 1` | 格式版本 |
| `Extension = ".nasim"` | 扩展名 |
| `GetFileName(bundleName)` | 安全文件名 |
| `Write(bundleName, manifestBytes, stamps)` | 写缓存 |
| `TryRead(data, out bundleName, out manifestBytes, out stamps, out error)` | 读缓存 |
| `IsFresh(stamps, timestampProvider)` | 时间戳全部一致才为真 |

#### 11.14.2 模拟清单模型

```csharp
public sealed class SimulateManifest
{
    public SimulateManifest(
        PackageManifest baseManifest,
        IReadOnlyDictionary<string, string> projectPathsByAddress,
        IReadOnlyDictionary<string, string> identifiersByAddress);

    public PackageManifest BaseManifest { get; }
    public IReadOnlyDictionary<string, string> ProjectPathsByAddress { get; }
    public IReadOnlyDictionary<string, string> IdentifiersByAddress { get; }
}
```

`SimulateManifestSerializer`：

```csharp
public const int Magic = 0x4E41534D;
public const int FormatVersion = 1;

public static byte[] ToBytes(SimulateManifest manifest);
public static bool TryFromBytes(byte[] data, out SimulateManifest manifest, out string error);
```

二进制布局：魔数、格式版本、基础清单字节（长度前缀）、工程路径映射、标识映射。两个映射都按 key 排序写出。

#### 11.14.3 运行期模拟清单提供者

```csharp
public SimulateManifestProvider(
    bool isEditorSimulateMode,
    string cacheDirectory,
    Func<string, long> timestampProvider);

public bool TryGetManifest(string bundleName, out byte[] manifestBytes);
```

非编辑器模拟模式、缓存缺失、包名不一致或时间戳失效时返回 `false`。返回的是缓存里保存的字节（模拟清单字节），用 `SimulateManifestSerializer.TryFromBytes` 解析。

#### 11.14.4 完整接线

```csharp
#if UNITY_EDITOR
using System.Collections.Generic;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NextAsset.Loading;
using NextAsset.Manifest;

public static class EditorSimulation
{
    public static ResourcePackage Create(string packageName, string packageVersion)
    {
        CollectorConfig config = FindConfig();
        var context = new CollectorContext
        {
            Source = new AssetDatabaseCollectorSource(BuildPaths.ProjectRoot),
        };

        CollectResult collect = CollectorRunner.Run(config, context, packageName);
        if (!collect.Success)
        {
            UnityEngine.Debug.LogError(collect.ErrorMessage);
            return null;
        }

        PackageManifest manifest = ManifestWriter.BuildEditorSimulationManifest(
            collect, packageName, packageVersion);

        var engine = new EditorAssetEngine();
        var map = new Dictionary<string, string>();
        foreach (KeyValuePair<string, string> pair in collect.AddressByPath)
        {
            map[pair.Value] = pair.Key;   // 寻址键 -> 工程路径
        }

        engine.SetAddressPathMap(map);

        return NextAssetSystem.CreatePackage(
            packageName,
            EPackageMode.EditorSimulation,
            manifest,
            readOnly: null,
            writable: null,
            engine: engine,
            settings: LoadingSettings.Default);
    }

    private static CollectorConfig FindConfig()
    {
        string[] guids = UnityEditor.AssetDatabase.FindAssets("t:CollectorConfig");
        return UnityEditor.AssetDatabase.LoadAssetAtPath<CollectorConfig>(
            UnityEditor.AssetDatabase.GUIDToAssetPath(guids[0]));
    }
}
#endif
```

推进由自动驱动负责（宿主不必调 `NextAssetSystem.Tick()`）；进度必须在**同一进程**里被推进，跨进程不会共享内存态。`EditorAssetEngine` 的路径缓存是静态的；资源新增或改名后调用 `EditorAssetEngine.ResetPathCache()`。

### 11.15 构建报告与自定义扩展

#### 11.15.1 `BuildReport`

字段：

| 字段 | 说明 |
|---|---|
| `PackageName` / `PackageVersion` / `PackageNote` | 包信息 |
| `UnityVersion` / `BuildTarget` / `Pipeline` / `Compression` / `FileNameStyle` | 环境与配置 |
| `BuildTimeUtc` / `BuildSeconds` | 时间与耗时 |
| `OutputDirectory` / `OutputCacheDirectory` | 路径 |
| `AssetCount` / `BundleCount` | 计数 |
| `TotalAssetBytes` / `TotalBundleBytes` | 体积 |
| `CriticalTag` / `CriticalBytes` / `CriticalBudgetRatio` / `CriticalBudgetExceeded` | 关键资源预算 |
| `Bundles` | `List<BuildReportBundle>` |
| `Assets` | `List<BuildReportAsset>` |
| `Redundancies` | `List<BuildReportRedundancy>` |

`BuildReportBundle`：`BundleName`、`FileName`、`Size`、`FileHash`、`FileCrc`、`AssetCount`、`Tags`。
`BuildReportAsset`：`Address`、`ProjectPath`、`BundleName`、`Size`。
`BuildReportRedundancy`：`ProjectPath`、`BundleNames`、`DependentBundleCount`。

方法：

```csharp
public static BuildReport Create(BuildParameters parameters, string pipelineName, BuildResult result);
public static void Write(string filePath, BuildReport report);          // 缩进 JSON
public static bool TryRead(string filePath, out BuildReport report, out string error);
```

读取示例：

```csharp
using NextAsset.Editor.Build;

if (BuildReport.TryRead("Bundles/Android/core/1.0.0/core_1.0.0.report", out BuildReport report, out string error))
{
    UnityEngine.Debug.Log($"{report.BundleCount} 个包，{report.TotalBundleBytes} 字节");
}
else
{
    UnityEngine.Debug.LogWarning(error);
}
```

#### 11.15.2 冗余与预算报告

```csharp
RedundancyReport redundancy = RedundancyReporter.Generate(collect);
redundancy.Write(path);
string text = redundancy.ToText();
```

`RedundancyEntry`：`AssetPath`、`BundleNames`、`DependentBundleCount`。

```csharp
CriticalBudgetReport budget = CriticalBudgetReporter.Analyze(
    collect, config, context.Source, logger);
budget.Write(path);
```

`CriticalBudgetReport`：`CriticalTag`、`Threshold`、`CriticalBytes`、`TotalBytes`、`Exceeded`、`Ratio`、`ToText()`、`Write()`。

#### 11.15.3 自定义构建管线

```csharp
public interface IBuildPipeline
{
    string Name { get; }
    BuildResult Run(BuildParameters parameters, IBuildProgress progress);
}
```

实现后必须在 `BuildPipelineCatalog.Create` 的 `switch` 里注册，否则 `BuildRunner` 报 `未知构建管线: <name>`。目录是显式注册，不做反射发现。

```csharp
using NextAsset.Editor.Build;

public sealed class NoOpPipeline : IBuildPipeline
{
    public string Name => "NoOp";

    public BuildResult Run(BuildParameters parameters, IBuildProgress progress)
    {
        progress?.Stage("空构建", "什么也不做");
        var result = new BuildResult { Success = true };
        result.OutputDirectory = parameters.OutputDirectory;
        return result;
    }
}
```

#### 11.15.4 自定义资源来源

实现 `ICollectorAssetSource` 后传给 `CollectorContext.Source`：

```csharp
using System.Collections.Generic;
using NextAsset.Editor.Collector;

public sealed class ListSource : ICollectorAssetSource
{
    private readonly Dictionary<string, string[]> m_Dependencies;

    public ListSource(Dictionary<string, string[]> dependencies)
    {
        m_Dependencies = dependencies;
    }

    public IReadOnlyList<string> FindAssets(string folderOrPattern)
    {
        return new List<string>(m_Dependencies.Keys);
    }

    public IReadOnlyList<string> GetDependencies(string assetPath)
    {
        return m_Dependencies.TryGetValue(assetPath, out string[] deps)
            ? deps
            : System.Array.Empty<string>();
    }

    public bool Exists(string assetPath) => m_Dependencies.ContainsKey(assetPath);
    public long GetFileSize(string assetPath) => 0L;
    public long GetLastWriteTimeUtcTicks(string assetPath) => 0L;
}
```

示例里的 `FindAssets` 忽略了 `folderOrPattern`，只适合演示。真实来源必须按模式过滤，否则收集组会拿到不属于自己的资源。来源负责枚举与依赖；分包、寻址、冲突检测由 `CollectorRunner` 统一处理。

#### 11.15.5 开发探针

`NextAsset.Editor.Probe` 下有三个一次性探针，不属于产品接口：

- `AssetKeyProbe.Run()`：检查 AssetBundle 内部资源键是否为完整工程路径。
- `NameCollisionProbe.Run()`：检查同一包内同名资源的加载键冲突。
- `NameCollisionProbe2.Run()`：检查同名资源短名解析到哪个对象。

它们会创建临时资源并以 `EditorApplication.Exit` 结束进程，只在专用验证工程里用。

## 12. 端到端场景

### 12.1 离线首包

构建时：

1. `BuildSettings.BundledCopyOption = ClearAndCopyAll`。
2. 构建平台与运行平台一致。
3. 产物落到 `Assets/StreamingAssets/NextAsset/<包名>`。

运行时：

```csharp
FileAccessSet set = FileAccessFactory.Create(EFileAccessMode.Offline, "core");
byte[] manifestBytes = ReadBuiltinManifest(set.ReadOnly, "core");

var init = new PackageInitializeOperation(
    "core", EPackageMode.Offline, manifestBytes, null, null);
init.WaitForCompletion();

// 推进由自动驱动负责，不需要每帧 Tick()
```

适合不需要更新的单机、买量包、审核包。

### 12.2 联机热更

完整代码见 7.2。要点：

1. `RemoteService(baseUrl, packageName)` 的 `baseUrl` 是包目录，不是工程根。
2. `RemoteVersionOperation` 读 `{baseUrl}/{包名}.version`。
3. `UpdateManifestOperation` 读 `{baseUrl}/{包名}_{版本}.bytes`，校验后写到可写来源。
4. `DownloaderOperation` 的 URL 由 `service.GetBundleUrl(物理文件名)` 拼出。
5. 建包时 `readOnly` 用内置来源，`writable` 用下载落盘来源。
6. 加载前确认包体已经下载完成。

### 12.3 按标签首包 + 按需下载

构建端：

- 给需要随包发布的收集组打标签，例如 `first-package`。
- `BundledCopyOption = ClearAndCopyByTags`，`BundledCopyTags = "first-package"`。
- 其余包体只放到 CDN。

运行端：

```csharp
// 首次进入战斗前，只下载战斗相关标签
DownloaderOperation downloader = DownloaderOperation.FromTags(
    manifest,
    new[] { "battle" },
    service,
    DownloadSettings.Default,
    backend,
    set.Writable);

downloader.Begin();
while (!downloader.IsDone)
{
    downloader.Tick();
    yield return null;
}
```

加载未下载的包体会失败：`包体不存在: <文件名>`。业务需要先保证目标标签已下载，或把加载失败当作「需要下载」的信号。

### 12.4 多包

每个资源包有独立的清单、来源、缓存与调度：

```csharp
ResourcePackage core = NextAssetSystem.CreatePackage(
    "core", EPackageMode.Online, coreManifest, set.ReadOnly, set.Writable, null, LoadingSettings.Default);

ResourcePackage battle = NextAssetSystem.CreatePackage(
    "battle", EPackageMode.Online, battleManifest, battleSet.ReadOnly, battleSet.Writable, null, LoadingSettings.Default);
```

注意：

- 一个清单只描述一个资源包内的包体。跨资源包的依赖不在清单里，需要业务先初始化被依赖的包。
- 包名必须唯一；同名包不会替换。
- 调度槽位是每包独立的，多个包不会互相排队。

### 12.5 场景流

```text
启动场景（随包）
  -> 初始化 core 包
  -> 加载 Home 场景（Additive 或 Single）
  -> 进入战斗：下载 battle 包 -> 初始化 battle 包 -> 加载 Battle 场景（Additive，延迟激活）
  -> 退出战斗：Battle 场景 Unload -> battle 包 NotifySceneUnloaded
  -> 回 Home
```

关键点：

- 加载场景前确保包体可用。
- 延迟激活用于「加载完但先不切」。
- 卸载后调用 `NotifySceneUnloaded`，否则包体要等延迟卸载时间窗。
- `SceneManager.LoadSceneAsync` 只在 play mode 可用。

### 12.6 内存与卸载

| 目标 | 做法 |
|---|---|
| 单个资源不再使用 | `handle.Release()` |
| 立即回收引用归零的包体 | `package.ForceUnloadUnused()` |
| 切场景后立即回收 | `package.NotifySceneUnloaded()` |
| 引用归零立即卸载 | `new LoadingSettings(0)` |
| 销毁整个包 | `NextAssetSystem.DestroyPackage(name)` 或 `PackageDestroyOperation` |
| 退出游戏 | `NextAssetSystem.DestroyAll()` |

建议：

- 长生命周期资源（UI 图集、配置）持有句柄到退出。
- 短生命周期资源（战斗特效、临时预制体）用完立即释放。
- 切场景统一调用 `NotifySceneUnloaded`。
- 不要依赖 `DestroyAll` 释放业务对象；它只处理包内资源与包体。

### 12.7 编辑器模拟迭代

适合美术/策划在编辑器里改资源后立刻看效果：

1. 配好 `CollectorConfig`。
2. 运行时走 11.14.4 的接线，或者用 `EditorSimulate` 管线生成缓存后由 `SimulateManifestProvider` 读取。
3. 每次进入 play mode 重新收集，保证清单与工程资源一致。
4. 资源新增或改名后调用 `EditorAssetEngine.ResetPathCache()`。

限制：

- 编辑器模拟不验证真实打包结果。包体命名、压缩、加密、首包拷贝只能在真机构建里验证。
- 场景在编辑器模拟里仍走 `SceneManager`，只能在 play mode 验证。
- 自定义寻址键必须注入 `SetAddressPathMap`，否则按工程路径查找会失败。

## 13. 错误与排查

### 13.1 加载

| 错误文本 | 原因 | 处理 |
|---|---|---|
| `清单未就绪` | `ResourcePackage.Manifest` 为 null | 先初始化清单 |
| `寻址键不存在: X` | 清单里没有该地址 | 检查大小写与收集规则 |
| `包下标越界: N` | 清单条目损坏 | 重新构建清单 |
| `包体不存在: X` | 只读/可写来源都没有该文件 | 检查命名样式、下载是否完成、内置目录 |
| `依赖包加载失败` | 依赖包体读取或创建失败 | 先解决依赖包的 `包体不存在` / 创建失败 |
| `无法解析包内加载名: X` | 引擎拒绝 `AssetName` | 检查清单的 `AssetName` 与引擎映射 |
| `包创建请求创建失败: X` | 引擎创建请求返回 null | 检查包体字节是否为空 |
| `包创建失败` | 本机异步请求失败 | 检查包体是否损坏、平台是否支持 |
| `资源包已销毁` | 加载途中包被销毁 | 重新初始化包 |
| `加载失败` | 兜底错误 | 看更早的错误或引擎日志 |
| `提供者未关联资源包` | 内部装配错误 | 不要手工构造提供者 |

### 13.2 清单

| 错误文本 | 原因 | 处理 |
|---|---|---|
| `清单字节序列为空` | 传入 null 或空数组 | 检查读取结果 |
| `完整性校验失败：CRC32 不匹配：期望 ...，实际 ...` | 字节损坏或被截断 | 重新下载/重新构建 |
| `不支持的清单格式版本 N（支持 1..2）` | 版本高于当前实现 | 升级运行库或降低构建版本 |
| `解密失败：已启用解密但未挂载解密器` | `Decrypt = true` 但 `Decryptor = null` | 挂载 `IManifestDecryptor` |
| `解密失败：...` | 解密器返回失败 | 检查密钥与包名 |
| `清单缺少格式版本：...` | 字节不是清单 | 确认文件类型 |

### 13.3 下载

| 错误文本 | 原因 | 处理 |
|---|---|---|
| `HTTP 404：...` | URL 错误 | 检查 `baseUrl` 与文件名 |
| `文件大小不符：期望 X，实际 Y` | 内容截断或服务端返回错误内容 | 检查 CDN |
| `CRC32 不符：期望 ...，实际 ...` | 内容损坏 | 重试或换源 |
| `内容哈希不符：期望 ...，实际 ...` | `FileCrc` 为 0 时按内容哈希校验，结果不符 | 检查构建端哈希口径 |
| `重试次数已耗尽：...` | 超过 `MaxRetries` | 检查网络或增大重试 |
| `写入目标位置失败：...` | 可写来源拒绝写入 | 检查沙盒权限；WebGL 不支持写入 |
| `服务端起始偏移超出已收内容：...` | 服务端返回的 `ServedFromOffset` 不可信 | 检查后端实现 |
| `下载失败：a,b` | 至少一个任务失败 | 看 `FailedBundles` 与各任务 `Error` |
| `请求者已全部释放` | 所有请求者 `Release` 后任务被取消 | 正常现象；不要再读结果 |

### 13.4 文件访问

| 错误文本 | 原因 | 处理 |
|---|---|---|
| `路径越出来源根目录` | 传入绝对路径或 `..` 越界 | 只传来源内相对路径 |
| `路径为空` | 空字符串 | 检查参数 |
| `只读来源不支持该操作` | 对内置/编辑器来源写入或删除 | 写入走沙盒或平台来源 |
| `文件不存在: X` | 目标缺失 | 检查路径与产物 |
| `包解密失败: ...` | 解密器失败 | 检查密钥与文件名 |
| `写入数据为空` | `WriteAllBytes(path, null)` | 传非空字节 |

### 13.5 构建与收集

| 错误文本 | 原因 | 处理 |
|---|---|---|
| `未找到构建设置资产 ...，且命令行未提供 -nextAssetConfig` | 没有设置资产 | 创建 `BuildSettings` 或传参数 |
| `未选择收集配置（CollectorConfig）` | `BuildParameters.Config` 为空 | 先创建并挂载收集配置 |
| `构建设置没有关联收集配置` | 批处理使用的设置资产没有 `CollectorConfig` | 挂载配置或传 `-nextAssetConfig` |
| `收集配置里没有可构建的包: ...` | `-nextAssetPackage all` 但配置里没有启用的包 | 启用包或指定包名 |
| `包 X 构建失败: ...` | 批处理逐包构建时某个包失败 | 看该包的收集/打包错误 |
| `缺少收集资源来源` | `BuildParameters.Context.Source` 为空 | 传 `AssetDatabaseCollectorSource` 或自定义来源 |
| `包名不得为空` | `BuildParameters.PackageName` 为空 | 设置包名 |
| `未知构建管线: X` | 管线名不在目录 | 用已注册管线或先注册自定义管线 |
| `构建管线未返回结论` | 管线返回 null | 检查自定义管线实现 |
| `命令行指定的收集配置不存在: X` | 路径不是有效资产 | 使用 `Assets/...` 资产路径 |
| `命令行指定的构建管线未知: X` | 管线名不在目录 | 用 `ScriptableBundle`（默认）、`AssetBundle` 或 `EditorSimulate` |
| `命令行指定的包体命名样式未知: X` | 枚举解析失败 | 用三个合法值 |
| `收集配置里没有名为 X 的收集包` | 包名不匹配 | 检查 `CollectorConfig.Packages` |
| `收集组 X 未收集到任何资源` | 路径/通配/忽略规则过滤掉了全部 | 检查 `CollectPath` 与 `IgnorePatterns` |
| `循环依赖: ...` | 资源依赖成环 | 断开依赖 |
| `寻址冲突: ...` | 多个资源映射到同一地址 | 改用显式映射或按文件名 |
| `包名非法（必须是安全单段名）: X` | 包名含 `/`、`\` 或 `..` | 改名 |
| `包名重名且内容不同: X` | 不同组的包名相同但内容不同 | 改名或合并组 |
| `资源路径含 Unicode 格式控制字符: ...` | 文件名含不可见控制字符 | 重命名资源 |
| `存在未保存的场景，请先保存后再构建` | 场景有未保存修改 | 保存场景 |
| `正在构建播放器，不能同时构建资源包` | 播放器构建中 | 等构建结束 |
| `未选择目标平台` | `BuildTarget.NoTarget` | 切换平台 |
| `按标签拷贝首包时必须填写标签` | 拷贝选项按标签但标签为空 | 填 `BundledCopyTags` |
| `拒绝删除工程目录之外的路径: X` | 输出目录越界 | 把输出目录放到工程内 |
| `构建异常: ...` | 管线抛异常 | 看堆栈与阶段日志 |

### 13.6 已知行为差异

- `InstantiateAsync` 返回基类，外部拿不到实例引用；需要实例时用 `Instantiate()`。
- 句柄不是 `AsyncOperationBase`，不能 `await`。
- `NextAssetSettings.DiskLoadReservedSlots` 当前没有被调度器读取。
- `NextAssetSettings.LogLevel` 不会自动配置 `NextLogger`。
- `PackageInitializeOperation` 不装配包体解密器。
- WebGL 平台来源不支持写入。
- `BuiltinFileAccess` 在 Android / WebGL 上不能用 `File` API 读首包；需要平台来源或自定义 `IFileAccess`。
- `DownloaderOperation` 不跳过已存在文件，也没有跨会话断点续传。

## 14. 测试与验证

### 14.1 EditMode

```bash
UNITY=/Applications/Unity/Unity.app/Contents/MacOS/Unity

"$UNITY" \
  -batchmode -nographics \
  -projectPath "$(pwd)" \
  -runTests -testPlatform EditMode \
  -testResults /tmp/nextasset-editmode.xml
```

### 14.2 PlayMode

```bash
"$UNITY" \
  -batchmode -nographics \
  -projectPath "$(pwd)" \
  -runTests -testPlatform PlayMode \
  -testResults /tmp/nextasset-playmode.xml
```

注意：

- `-runTests` 不要加 `-quit`；加了会静默空跑。
- 判据是结果 XML 的 `total` / `passed` / `failed`，不是退出码。
- 编译错误会以 `error CS` 出现在日志里；逐条 grep。
- 本机 Unity 路径按实际安装调整。

### 14.3 发版

版本号的真源是 `Assets/NextAsset/package.json` 的 `version`；发版时它、`Assets/NextAsset/CHANGELOG.md`
的条目与 git tag `vX.Y.Z` 必须三者一致。一条命令判定：

```bash
python3 Tools/ci/check_version_tag.py
# OK version 0.3.0 与 CHANGELOG、tag 一致
```

发版顺序：改 `package.json` → 在 `CHANGELOG.md` 顶部加 `## [X.Y.Z]` 一节 → 提交 → `git tag -a vX.Y.Z` →
分别推 `main` 与 tag。常见失败与修法：

| 输出 | 含义 | 修法 |
| --- | --- | --- |
| `HEAD 上的 tag 是 …，但 package.json 的 version 是 …` | 发版提交与 tag 不一致 | 二者对齐后再打 tag |
| `CHANGELOG 缺少 ## [X.Y.Z] 条目` | 改了版本号没写记录 | 按版本补一节 |
| `version … 低于已发布的 v…` | 版本号回退 | 调回不小于最新 tag 的号 |

发版后的普通提交不必立即升版本号：`check_version_tag.py` 允许 `version` 与最新 tag 相等，
只在版本号**回退**或 **HEAD 自带 tag 却与版本号不符**时报错。

### 14.3 测试覆盖

| 程序集 | 覆盖 |
|---|---|
| `NextAsset.Foundation.Editor.Tests` | 缓冲读写、CRC32、优先级调度、异步操作 |
| `NextAsset.Manifest.Editor.Tests` | 清单往返、完整性、解密、命名 |
| `NextAsset.Loading.Editor.Tests` | 句柄、引用计数、优先级透传 |
| `NextAsset.Download.Editor.Tests` | 任务状态、重试、调度、统计 |
| `NextAsset.FileAccess.Editor.Tests` | 七方法契约、路径边界、解密 |
| `NextAsset.Platforms.Editor.Tests` | 桥接选择与回落 |
| `NextAsset.BuildToolchain.Editor.Tests` | 收集、分包、构建管线、报告 |
| `NextAsset.Download.Tests` | 真实时间下的下载冒烟 |
| `NextAsset.Loading.Tests` | 加载冒烟 |
| `SpaceShooter.Tests` | 样例端到端 |

### 14.4 样例

`Assets/Samples/Space Shooter` 是完整接入示例：

- `GameScript/Runtime/PatchLogic/FsmNode/FsmInitializePackage.cs`：三种模式初始化。
- `FsmRequestPackageVersion.cs` / `FsmUpdatePackageManifest.cs`：版本与清单原语。
- `FsmCreateDownloader.cs` / `FsmDownloadPackageFiles.cs`：下载器与进度。
- `GameLogic/GamePackageBuilder.cs`：离线/联机装配。
- `Editor/SpaceShooterEditorSimulation.cs`：编辑器模拟。

编辑器内可以直接跑 `SpaceShooterSmoke` / `SpaceShooterEditorSimulation` 的 `-executeMethod` 做冒烟；行为类结论以它们为准。

## 附录 A 公开类型索引

本索引列出 `Assets/NextAsset` 的全部公开类型。正文按使用频率展开成员签名；未展开的成员可在同名源码文件里查看。

### A.1 运行时

| 类型 | 一句话 |
|---|---|
| `NextAssetSystem` | 全局包注册表与每帧驱动 |
| `ResourcePackage` | 资源包实例与加载入口 |
| `EPackageMode` | `EditorSimulation` / `Offline` / `Online` |
| `PackageInitializeOperation` | 装配来源、解析清单、注册包 |
| `PackageDestroyOperation` | 销毁包 |
| `HandleBase` | 句柄基类 |
| `AssetHandle` | 单资源句柄 |
| `SubAssetsHandle` | 子资源集合句柄 |
| `AllAssetsHandle` | 全部资源句柄（当前实现同子资源） |
| `SceneHandle` | 场景句柄 |
| `ProviderBase` | 提供者基类 |
| `AssetProvider` | 资源/子资源提供者 |
| `SceneProvider` | 场景提供者 |
| `ELoadKind` | 加载种类 |
| `BundleCache` | 包加载器集合与延迟卸载 |
| `BundleLoader` | 单个包体的引用计数与优先级 |
| `LoadBundleOperation` | 读取包体并创建本机包 |
| `LoadingSettings` | 延迟卸载与槽位设置 |
| `IAssetEngine` | 引擎抽象 |
| `IEngineRequest` | 引擎请求抽象 |
| `UnityAssetEngine` | 真机引擎 |
| `EditorAssetEngine` | 编辑器模拟引擎（仅编辑器） |
| `AsyncOperationBase` | 异步操作基类 |
| `AsyncOperationSystem` | 全局操作系统 |
| `EOperationStatus` | 操作状态 |
| `OperationAwaiter` | await 适配 |
| `PriorityScheduler` | 优先级调度器 |
| `ELane` | VIP / Normal 车道 |
| `SharedWorkRegistry` | 请求者与依赖优先级登记 |
| `NextAssetSettings` | 槽位、老化、日志设置 |
| `NextLogger` | 分级日志 |
| `ELogLevel` | 日志级别 |
| `BufferWriter` / `BufferReader` | 小端二进制读写 |
| `CRC32` | CRC32 计算与增量更新 |
| `PathUtility` | 路径规整 |
| `PackageManifest` | 清单容器与索引 |
| `AssetEntry` | 资源条目 |
| `BundleEntry` | 包条目 |
| `EFileNameStyle` | 包体命名样式 |
| `BundleFileNaming` | 包体文件名派生 |
| `PackageFileNaming` | 包级产物文件名 |
| `ManifestSerializer` / `ManifestDeserializer` | 清单二进制读写 |
| `ManifestReadOptions` | 读取选项 |
| `ManifestJson` / `ManifestJsonAsset` / `ManifestJsonBundle` / `ManifestJsonSerializer` | 可读清单 |
| `IntegrityCheck` | CRC32 包装与校验 |
| `AddressRules` | 寻址规则求值 |
| `AddressConflict` / `AddressConflictChecker` | 寻址冲突 |
| `IManifestDecryptor` | 清单解密挂载点 |
| `EFileReadStatus` / `PackageVersionFile` | 版本记录与包哈希 |
| `IFileAccess` | 文件来源七方法 |
| `FileAccessResult` / `FileAccessResult<T>` | 文件操作结果 |
| `FileAccessBase` | 物理目录来源基类 |
| `BuiltinFileAccess` | 内置只读来源 |
| `EditorFileAccess` | 编辑器工程来源 |
| `SandboxFileAccess` | 沙盒可写来源 |
| `PlatformFileAccess` | 平台来源 |
| `EFileAccessMode` / `FileAccessSet` / `FileAccessFactory` | 来源装配 |
| `FileRootResolver` | 内置根/沙盒根 |
| `IBundleDecryptor` | 包体解密挂载点 |
| `IPlatformBridge` / `UnavailablePlatformBridge` | 平台桥接口与默认实现 |
| `EPlatformBridgeKind` / `PlatformBridgeSelector` | 平台桥选择 |
| `RemoteService` | 远端 URL 拼接 |
| `RemoteRequestOperation` | 请求骨架 |
| `RemoteVersionOperation` | 版本请求 |
| `UpdateManifestOperation` | 清单更新 |
| `IDownloadBackend` | 下载后端接口 |
| `EDownloadBackendStatus` / `DownloadBackendProgress` | 后端状态与进度 |
| `UnityWebDownloadBackend` | 标准网络后端 |
| `SimulatedDownloadBackend` | 模拟后端 |
| `DownloadSettings` / `DownloadHash` | 下载设置与哈希 |
| `DownloadRequest` / `DownloadTask` / `EDownloadTaskState` | 下载任务 |
| `DownloadTaskRegistry` | 任务登记 |
| `DownloadScheduler` | 下载调度 |
| `DownloadStatistics` | 下载统计 |
| `DownloaderOperation` | 批量下载入口 |
| `SimulateManifestCacheFormat` | 模拟清单缓存格式 |
| `SimulateManifestProvider` | 运行期读取模拟清单缓存 |

### A.2 编辑器

| 类型 | 一句话 |
|---|---|
| `CollectorConfig` | 收集配置资产 |
| `CollectorPackage` | 收集包 |
| `CollectGroup` | 收集组 |
| `EBundlePackStrategy` | 整组/每资源/按一级目录 |
| `EAddressRule` | 四种寻址规则 |
| `CollectorRule` | 通配、收集根、寻址规则构造 |
| `CollectorRunner` | 收集主流程 |
| `CollectorContext` | 收集上下文 |
| `CollectResult` / `CollectedBundle` / `ECollectFailure` | 收集结果 |
| `ICollectorAssetSource` | 收集资源来源 |
| `AssetDatabaseCollectorSource` | AssetDatabase 来源 |
| `DependencyClosure` / `DependencyCollector` | 依赖闭包 |
| `CollectorAssetFilter` | 可打包资源过滤 |
| `BundlePackStrategies` | 分包策略 |
| `CollectorMappingFile` | 显式映射文件读取 |
| `AssetPathValidator` | Unicode 控制字符检查 |
| `CollectorWindow` / `BuilderWindow` / `ReporterWindow` | 三个窗口 |
| `BuildSettings` / `BuildSettingsUtility` | 构建设置资产 |
| `EBundleCompression` | 压缩方式 |
| `EFileNameStyle` | 包体命名（运行时同名枚举） |
| `EBundledCopyOption` / `BundledCopyOptions` | 首包拷贝 |
| `BuildParameters` / `BuildResult` / `BuildStage` | 构建输入与结论 |
| `IBuildPipeline` / `IBuildProgress` | 管线与进度 |
| `BuildPipelineCatalog` | 管线注册表 |
| `BuildRunner` | 构建入口与清理 |
| `AssetBundleBuildPipeline` | 真机构建管线 |
| `EditorSimulateBuildPipeline` | 编辑器模拟管线 |
| `BuildPipelineRunner` / `BuildRunResult` | 收集->包体->产物 |
| `BuildOutput` / `BundleArtifact` | 包体产物 |
| `IBundlePayloadWriter` / `AssetBundlePayloadWriter` | 包体写出 |
| `ManifestWriter` | 清单、模拟清单、运行期产物写出 |
| `SimulateManifest` / `SimulateManifestSerializer` | 模拟清单模型与序列化 |
| `SimulateManifestCache` | 模拟清单缓存 |
| `BuildReport` / `BuildReportBundle` / `BuildReportAsset` / `BuildReportRedundancy` | 构建报告 |
| `RedundancyEntry` / `RedundancyReport` / `RedundancyReporter` | 冗余报告 |
| `CriticalBudgetReport` / `CriticalBudgetReporter` | 关键资源预算 |
| `BuildCommand` | 批处理入口 |
| `BuildPaths` | 目录解析与删除安全边界 |
| `AssetDependencyDatabase` | 依赖缓存库 |
| `FileHashUtility` | MD5 内容哈希与 CRC32 |
| `IBundleEncryptor` / `IManifestEncryptor` / `EncryptionNone` / `EncryptionCatalog` | 构建侧加密 |
| `AssetKeyProbe` / `NameCollisionProbe` / `NameCollisionProbe2` | 一次性开发探针 |

## 附录 B 常量与默认值

### B.1 优先级

| 常量 | 值 |
|---|---|
| `NextAssetSettings.CriticalPriority` | 1000 |
| `NextAssetSettings.NormalPriority` | 0 |
| `NextAssetSettings.BackgroundPriority` | -100 |
| `DownloadSettings.CriticalPriority` | 1000 |

### B.2 运行时设置

| 项 | 默认 |
|---|---|
| `NextAssetSettings.Default.TotalSlots` | 8 |
| `NextAssetSettings.Default.VipReservedSlots` | 2 |
| `NextAssetSettings.Default.DiskLoadReservedSlots` | 1 |
| `NextAssetSettings.Default.AgingIntervalSeconds` | 5.0 |
| `NextAssetSettings.Default.AgingBoostPerStep` | 100 |
| `NextAssetSettings.Default.AgingMaxBoost` | 900 |
| `NextAssetSettings.Default.LogLevel` | `Warning` |
| `LoadingSettings.Default.UnloadDelaySeconds` | 30.0 |

### B.3 下载设置

| 项 | 默认 |
|---|---|
| `TotalConcurrency` | 8 |
| `VipReservedSlots` | 2 |
| `NormalConcurrency` | 6 |
| `MaxStartsPerFrame` | 4 |
| `MaxRetries` | 3 |
| `BackoffSeconds` | 1.0 / 2.0 / 4.0 |
| `AgingIntervalSeconds` | 5.0 |
| `AgingBoostPerStep` | 100 |
| `AgingMaxBoost` | 900 |
| `HashProvider` | CRC32 小写八位十六进制 |

### B.4 清单与缓存

| 项 | 值 |
|---|---|
| `PackageManifest.CurrentFormatVersion` | 4 |
| `SimulateManifestSerializer.Magic` | `0x4E41534D` |
| `SimulateManifestSerializer.FormatVersion` | 1 |
| `SimulateManifestCacheFormat.Magic` | `0x4E41534D` |
| `SimulateManifestCacheFormat.FormatVersion` | 1 |
| `SimulateManifestCacheFormat.Extension` | `.nasim` |
| `SimulateManifestCache.CacheFolderName` | `NextAsset/SimulateManifest` |

### B.5 枚举数值

| 枚举 | 值 |
|---|---|
| `EPackageMode` | `EditorSimulation = 0`、`Offline = 1`、`Online = 2` |
| `EFileNameStyle` | `HashName = 0`、`BundleName = 1`、`BundleName_HashName = 2` |
| `EBundleCompression` | `LZ4 = 0`、`LZMA = 1`、`Uncompressed = 2` |
| `EBundledCopyOption` | `None = 0`、`ClearAndCopyAll = 1`、`ClearAndCopyByTags = 2`、`OnlyCopyAll = 3`、`OnlyCopyByTags = 4` |
| `EBundlePackStrategy` | `WholeFolder = 0`、`PerAsset = 1`、`MergeByTopLevelFolder = 2` |
| `EAddressRule` | `PathWithoutExtension = 0`、`PrefixRewrite = 1`、`ExplicitMapping = 2`、`AddressByFileName = 3` |
| `ELane` | `Vip = 0`、`Normal = 1` |
| `ELoadKind` | `Asset = 0`、`SubAssets = 1`、`All = 2`、`Scene = 3` |
| `ELogLevel` | `Debug = 0`、`Info = 1`、`Warning = 2`、`Error = 3` |
| `EOperationStatus` | `NotStarted = 0`、`Running = 1`、`Succeeded = 2`、`Failed = 3` |
| `EDownloadTaskState` | `Waiting = 0`、`Transferring = 1`、`Verifying = 2`、`Writing = 3`、`Succeeded = 4`、`Failed = 5`、`Cancelled = 6`、`Paused = 7` |
| `EDownloadBackendStatus` | `Pending = 0`、`Completed = 1`、`Failed = 2` |
| `EPlatformBridgeKind` | `Unavailable = 0`、`Wechat = 1`、`Douyin = 2`、`WebGL = 3` |
| `ECollectFailure` | `None = 0`、`EmptyGroup = 1`、`CyclicDependency = 2`、`AddressConflict = 3`、`MissingMappingFile = 4`、`InvalidGroup = 5`、`InvalidBundleName = 6`、`InvalidAssetPath = 7` |
| `EFileReadStatus` | `Found`、`NotFound`、`Empty` |

## 附录 C 产物与目录

### C.1 运行时目录

| 用途 | 编辑器 | 真机 |
|---|---|---|
| 内置只读根 | `Assets/StreamingAssets/NextAsset/<包名>` | `<streamingAssetsPath>/NextAsset/<包名>` |
| 沙盒可写根 | `Library/NextAssetCache/NextAsset/<包名>` | `<persistentDataPath>/NextAsset/<包名>` |
| 模拟清单缓存 | `Library/NextAsset/SimulateManifest` | 不适用 |
| 依赖缓存库 | `Library/NextAsset/AssetDependencyDB.bin` | 不适用 |

### C.2 构建目录

| 用途 | 路径 |
|---|---|
| 包根 | `Bundles/<平台>/<包名>`（默认） |
| 中间产物 | `<包根>/OutputCache` |
| 交付目录 | `<包根>/<版本>` |
| 内置目录 | `Assets/StreamingAssets/NextAsset/<包名>` |

### C.3 交付产物

| 文件 | 内容 |
|---|---|
| `<包名>_<版本>.bytes` | 清单二进制，尾部 CRC32 |
| `<包名>_<版本>.json` | 可读清单 |
| `<包名>_<版本>.hash` | 清单载荷（不含尾部 CRC32）的 CRC32 |
| `<包名>.version` | 当前版本号 |
| `<包名>_<版本>.simulate.bytes` | 编辑器模拟清单 |
| `<包名>_<版本>.redundancy.txt` | 冗余报告 |
| `<包名>_<版本>.critical-budget.txt` | 关键资源体积报告 |
| `<包名>_<版本>.report` | 构建报告 JSON |
| 包体文件 | 文件名由命名样式决定 |

### C.4 首包拷贝

拷贝到内置目录的内容：

- 清单二进制
- 包哈希
- 版本记录
- 按选项筛选后的包体

不拷贝：

- 可读 JSON 清单
- 构建报告
- 冗余报告
- 关键资源体积报告

## 结语

最小接入顺序：

1. 用 `CollectorConfig` 描述收集范围。
2. 用 `BuildSettings` + `BuildRunner` 或 Builder Window 构建。
3. 用 `FileAccessFactory` 装配来源。
4. 用 `PackageBootstrapOperation`（首选）、`PackageInitializeOperation` 或 `NextAssetSystem.CreatePackage` 建包。
5. 确认没有在自动驱动生效时又自己调 `NextAssetSystem.Tick()`（要接管节拍请用 `ManualTick()`）。
6. 用 `LoadAssetAsync` / `LoadSceneAsync` 加载，轮询 `IsDone`，用完 `Release()`。
7. 需要热更新时接 `RemoteVersionOperation` -> `UpdateManifestOperation` -> `DownloaderOperation`。

遇到与本文不一致的行为，以源码和测试为准；如果确认是文档错误，按项目约定更新本文并补一条可执行断言。
