---
artifact_type: plan
feature_id: nextasset-platform-adapters
version: 1
status: derived
design: .mozi/work/artifacts/nextasset/2026-10-14-platform-adapters-design.md
design_version: 1
---

# 计划：PlatformAdapters（平台适配：微信、抖音、WebGL）

## 任务单元序列

### T-01 实现默认桥接与不可用语义

- 目标：在无平台定义时提供可编译的兜底桥接，全部能力返回不可用。
- 前置依赖：file-access 计划 T-04、download-system 计划 T-01。
- 范围：`Assets/NextAsset/Runtime/Platforms/PlatformBridge.cs`、`Assets/NextAsset/Runtime/Platforms/DefaultPlatformBridge.cs`。
- 做法：桥接接口沿用文件访问切片定义的形状；默认桥接的每个方法返回不可用结论并携带描述；本目录不得引用任何平台 SDK 符号。
- 完成定义 DoD：默认桥接全部方法返回不可用结论且不抛异常；工程在无平台定义下编译通过。
- 验证：VS7，由 PlatformBridgeFallbackTests 断言 AC-6、AC-8。

### T-02 实现桥接选择逻辑

- 目标：按条件编译与运行时环境选出唯一桥接，选择结果对上层不可见。
- 前置依赖：T-01。
- 范围：`Assets/NextAsset/Runtime/Platforms/PlatformBridgeSelector.cs`。
- 做法：以条件编译与运行时环境判定选择微信、抖音、WebGL 或默认桥接；选择结果缓存于装配阶段，不在每次调用时重新判定；上层仅通过接口访问。
- 完成定义 DoD：无平台定义时选择默认桥接；选择逻辑可被测试直接调用并返回预期类型。
- 验证：VS7，由 PlatformBridgeFallbackTests 断言 AC-7。

### T-03 实现微信小游戏桥接

- 目标：把微信平台的文件与网络接口翻译为桥接语义。
- 前置依赖：T-02。
- 范围：`Assets/NextAsset/Runtime/Platforms/WechatPlatformBridge.cs`。
- 做法：整体包裹在微信平台条件编译内；文件存在性、读字节、写字节、删文件、列目录、查询大小映射到平台文件接口；网络请求映射到平台请求接口并暴露进度与取消；平台错误转换为失败结论并附带描述；桥接以同步语义返回结果，异步等待由调用方按平台回调推进。
- 完成定义 DoD：在启用微信平台定义的编译目标下工程编译通过；桥接接口的全部方法均有实现且无未实现分支。
- 验证：VS7（编译检查）与真机人工验证 AC-1、AC-2。

### T-04 实现抖音小游戏桥接

- 目标：提供与微信桥接同等语义的文件与网络能力。
- 前置依赖：T-03。
- 范围：`Assets/NextAsset/Runtime/Platforms/DouyinPlatformBridge.cs`。
- 做法：整体包裹在抖音平台条件编译内；方法与语义与微信桥接逐项对应，仅平台接口名称与回调形态不同；错误归一方式与微信一致。
- 完成定义 DoD：在启用抖音平台定义的编译目标下工程编译通过；接口方法与微信桥接逐项对应。
- 验证：VS7（编译检查）与真机人工验证 AC-3。

### T-05 实现 WebGL 桥接

- 目标：读取与网络可用，写入与删除不可用，包体不落盘。
- 前置依赖：T-02。
- 范围：`Assets/NextAsset/Runtime/Platforms/WebGLPlatformBridge.cs`。
- 做法：整体包裹在 WebGL 条件编译内；写入与删除直接返回不可用结论；读取依赖可用的数据来源；网络请求通过浏览器可用传输方式发起；版本记录与清单通过可写存储读写。
- 完成定义 DoD：在 WebGL 编译目标下工程编译通过；写入包体路径的行为返回不可用且本地持久化存储中不出现包体文件。
- 验证：VS7（编译检查）与浏览器人工验证 AC-4、AC-5。

### T-06 建立平台测试程序集并覆盖验收条件

- 目标：把 AC-6 至 AC-8 落成可运行测试，并记录真机验证结论。
- 前置依赖：T-05。
- 范围：`Assets/NextAsset/Tests/EditMode/Platforms`。
- 做法：新建 `Assets/NextAsset/Tests/EditMode/Platforms/NextAsset.Platforms.Tests.asmdef`；实现 `PlatformBridgeFallbackTests.cs` 覆盖默认桥接不可用语义、选择结果与无平台定义下的编译路径；对需要真机的条目在测试中标记为显式跳过并在计划执行记录中写明待验收。
- 完成定义 DoD：VS7 运行结果为全部测试通过且失败数为 0，真机相关条目处于跳过状态并记录待验收；AC-6 至 AC-8 每条至少有一个断言。
- 验证：VS7，并记录 AC-9 的人工验证结论。