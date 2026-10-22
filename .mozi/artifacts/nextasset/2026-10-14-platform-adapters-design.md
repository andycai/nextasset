---
artifact_type: design
feature_id: nextasset-platform-adapters
version: 3
status: approved
approved_at: 2026-10-14T14:07:00Z
frd: .mozi/work/artifacts/nextasset/2026-10-14-platform-adapters-frd.md
frd_version: 1
depends_on:
  - nextasset-file-access
  - nextasset-download-system
allowed_paths:
  - Assets/NextAsset/Runtime/Platforms
  - Assets/NextAsset/Tests/EditMode/Platforms
verification:
  - `"/Applications/Unity/Unity.app/Contents/MacOS/Unity" -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode -testFilter NextAsset.Platforms -testResults "$PWD/Logs/platforms-editmode.xml" -logFile "$PWD/Logs/platforms-editmode.log"`
---

# 设计：PlatformAdapters（平台适配：微信、抖音、WebGL）

## 上游引用

- FRD：`.mozi/work/artifacts/nextasset/2026-10-14-platform-adapters-frd.md`（版本 1）
- 切片标识：`nextasset-platform-adapters`
- 前置设计：`nextasset-file-access`、`nextasset-download-system`

## 架构决策

### 决策 1：桥接层而非文件访问实现

平台差异实现为**平台桥接**：一组窄接口，负责把平台 SDK 的原生能力翻译为字节读写与网络请求原语。文件访问与下载后端仍各只有一个实现类（分别属于前述两个切片），桥接只替换其内部的平台调用。

这条划分同时满足两条已确认约束：文件访问与下载后端的实现类不按平台拆分；平台差异不向上层暴露。

- **否决：每个平台一套文件访问实现**。会让上层在两个切片的装配与错误语义上出现平台分支。
- **否决：把平台调用内联进现有实现类**。会使文件访问与下载切片依赖平台 SDK，破坏其在无平台定义下的编译能力。

### 决策 2：桥接按平台条件编译，单次构建只有一个桥接生效

微信与抖音桥接各自整体包裹在平台条件编译内；未启用任何平台定义时使用默认桥接，其全部能力返回不可用结论。

### 决策 3：WebGL 不提供写入能力，只提供读取与网络

WebGL 桥接的存在性判断与读取依赖浏览器缓存与远端，写入与删除直接返回失败；版本记录与清单通过可写存储写入，包体不落盘。

### 决策 4：平台下载走桥接的网络原语，不改调度语义

平台下载复用下载切片的调度、重试、校验与统计，仅替换底层传输实现；因此平台下载不引入新的并发或优先级规则。

## 接口/数据/行为契约

### 桥接契约

平台桥接提供：文件存在性判断、读字节、写字节、删文件、列目录、查询大小、发起网络请求、查询网络请求进度、取消网络请求。所有方法以字节数组或结果对象交互，不暴露平台类型。

### 平台选择契约

桥接在装配阶段由条件编译与运行时环境共同决定：微信平台取微信桥接，抖音平台取抖音桥接，浏览器平台取 WebGL 桥接，其余情况取默认桥接。选择结果对上层不可见。

### 不可用语义契约

默认桥接的全部方法返回不可用结论并携带描述；上层收到不可用结论时按普通失败路径处理，不抛出异常。

### WebGL 契约

- 包体文件不写入本地持久化存储。
- 版本记录与清单可写入并读回。
- 网络请求通过浏览器可用的传输方式发起。

### 真机验证契约

微信真机验证为人工步骤，结论记录在验证记录中；未验证前相关验收条件保持待验收状态。

## 文件地图

| 文件 | 职责 |
|---|---|
| `Assets/NextAsset/Runtime/Platforms/PlatformBridgeSelector.cs` | 按条件编译与运行时环境选择桥接 |
| `Assets/NextAsset/Runtime/Platforms/WechatPlatformBridge.cs` | 微信小游戏桥接：文件接口与网络请求 |
| `Assets/NextAsset/Runtime/Platforms/DouyinPlatformBridge.cs` | 抖音小游戏桥接：文件接口与网络请求 |
| `Assets/NextAsset/Runtime/Platforms/WebGLPlatformBridge.cs` | WebGL 桥接：只读与网络，不落盘 |
| `Assets/NextAsset/Tests/EditMode/Platforms/NextAsset.Platforms.Tests.asmdef` | 测试程序集定义 |

桥接接口与其默认（不可用）实现由 `nextasset-file-access` 切片提供，位于 `Assets/NextAsset/Runtime/FileAccess/IPlatformBridge.cs`（接口 `IPlatformBridge` 与默认实现 `UnavailablePlatformBridge`）。本切片不重复定义接口，也不重复定义默认桥接，只负责选择逻辑与三个平台实现。
| `Assets/NextAsset/Tests/EditMode/Platforms/PlatformBridgeFallbackTests.cs` | 默认桥接不可用语义、选择结果与无平台定义下的编译路径 |

## 执行边界

- `allowed_paths`：`Assets/NextAsset/Runtime/Platforms`、`Assets/NextAsset/Tests/EditMode/Platforms`
- `depends_on`：`nextasset-file-access`、`nextasset-download-system`
- `verification`：VS7 运行平台桥接的 EditMode 测试（默认桥接与选择逻辑）；平台真机行为为人工验证项。
- 版本 3 变更：桥接接口与默认（不可用）桥接的归属统一到 `nextasset-file-access` 切片（`Runtime/FileAccess/IPlatformBridge.cs`），本切片不再重复定义 `PlatformBridge.cs` 与 `DefaultPlatformBridge.cs`，避免同一装配内出现两套桥接契约。
- 版本 2 变更：验证命令移除 `-quit`（Unity Test Framework 1.1.33 下 `-quit` 与 `-runTests` 互斥，编辑器会在测试执行前退出，导致退出码 0 但不执行任何测试、也不产出结果文件）。

## 需求与验收映射

| 需求/验收 | 契约 | 路径 | 验证 |
|---|---|---|---|
| REQ-1 | 桥接契约 | `Assets/NextAsset/Runtime/Platforms/WechatPlatformBridge.cs` | VS7 |
| AC-1 | 桥接契约 | `Assets/NextAsset/Runtime/Platforms/WechatPlatformBridge.cs` | VS7 |
| REQ-2 | 桥接契约 | `Assets/NextAsset/Runtime/Platforms/WechatPlatformBridge.cs` | VS7 |
| AC-2 | 桥接契约 | `Assets/NextAsset/Runtime/Platforms/WechatPlatformBridge.cs` | VS7 |
| REQ-3 | 桥接契约 | `Assets/NextAsset/Runtime/Platforms/DouyinPlatformBridge.cs` | VS7 |
| AC-3 | 桥接契约 | `Assets/NextAsset/Runtime/Platforms/DouyinPlatformBridge.cs` | VS7 |
| REQ-4 | WebGL 契约 | `Assets/NextAsset/Runtime/Platforms/WebGLPlatformBridge.cs` | VS7 |
| AC-4 | WebGL 契约 | `Assets/NextAsset/Runtime/Platforms/WebGLPlatformBridge.cs` | VS7 |
| REQ-5 | WebGL 契约 | `Assets/NextAsset/Runtime/Platforms/WebGLPlatformBridge.cs` | VS7 |
| AC-5 | WebGL 契约 | `Assets/NextAsset/Runtime/Platforms/WebGLPlatformBridge.cs` | VS7 |
| REQ-6 | 平台选择契约 | `Assets/NextAsset/Runtime/Platforms/PlatformBridgeSelector.cs` | VS7 |
| AC-6 | 平台选择契约 | `Assets/NextAsset/Runtime/Platforms/PlatformBridgeSelector.cs` | VS7 |
| REQ-7 | 桥接契约 | `Assets/NextAsset/Runtime/Platforms/PlatformBridgeSelector.cs` | VS7 |
| AC-7 | 桥接契约 | `Assets/NextAsset/Runtime/Platforms/PlatformBridgeSelector.cs` | VS7 |
| REQ-8 | 不可用语义契约 | `Assets/NextAsset/Runtime/Platforms/PlatformBridgeSelector.cs` | VS7 |
| AC-8 | 不可用语义契约 | `Assets/NextAsset/Tests/EditMode/Platforms/PlatformBridgeFallbackTests.cs` | VS7 |
| REQ-9 | 真机验证契约 | `Assets/NextAsset/Tests/EditMode/Platforms/PlatformBridgeFallbackTests.cs` | VS7 |
| AC-9 | 真机验证契约 | `Assets/NextAsset/Tests/EditMode/Platforms/PlatformBridgeFallbackTests.cs` | VS7 |

## 回归风险

- 平台 SDK 版本与接口名称会随平台方更新而漂移，是长期维护成本最高的部分；观察方式为真机验证与平台编译检查。
- 桥接接口一旦扩大，会同时影响文件访问与下载两个切片；保持窄接口是控制回归面的手段。
- 默认桥接的不可用语义是安全兜底，不得改为静默成功。