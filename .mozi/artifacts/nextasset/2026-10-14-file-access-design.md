---
artifact_type: design
feature_id: nextasset-file-access
version: 2
status: approved
approved_at: 2026-10-14T13:49:01Z
frd: .mozi/work/artifacts/nextasset/2026-10-14-file-access-frd.md
frd_version: 1
depends_on:
  - nextasset-foundation
allowed_paths:
  - Assets/NextAsset/Runtime/FileAccess
  - Assets/NextAsset/Tests/EditMode/FileAccess
verification:
  - `"/Applications/Unity/Unity.app/Contents/MacOS/Unity" -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode -testFilter NextAsset.FileAccess -testResults "$PWD/Logs/fileaccess-editmode.xml" -logFile "$PWD/Logs/fileaccess-editmode.log"`
---

# 设计：FileAccess（统一文件访问层与包解密挂载点）

## 上游引用

- FRD：`.mozi/work/artifacts/nextasset/2026-10-14-file-access-frd.md`（版本 1）
- 切片标识：`nextasset-file-access`
- 前置设计：`nextasset-foundation`

## 架构决策

### 决策 1：单接口七方法，不做能力协商

所有来源实现同一个七方法接口：存在性判断、整体读取、流式读取、写入、删除、列目录、查询大小。不支持的能力在实现内直接返回失败，不通过额外的能力查询接口提前暴露。

- **否决：把接口拆成只读与可写两组**。上层需要在两条路径上分别处理，分支数量翻倍且没有实际收益。
- **否决：为每个平台一个实现类**。已确认平台差异以条件编译收口在单一平台实现内。

### 决策 2：四来源在构造期装配，运行期不判定来源

运行模式决定装配哪一组来源：编辑器模拟使用编辑器来源；离线模式使用内置来源；联机模式使用内置来源加沙盒来源，平台运行时把沙盒来源替换为平台来源。装配完成后上层只面对一个来源对象。

### 决策 3：解密在读取出口统一施加

解密挂载点挂在来源实现内部，对整体读取与流式读取同时生效；写入路径不加密（加密由构建期完成）。未挂载时返回原始字节。

### 决策 4：列目录只列文件，目录不存在返回空

列目录返回该目录下的文件条目，不递归、不返回子目录项；目录不存在与目录为空返回同一结果（空集合）。这一取舍让「探测缓存目录」这类调用不需要区分两种异常。

### 决策 5：路径规整放在接口入口

所有方法入口先做路径规整（统一分隔符、折叠相对片段），保证实现内部只需处理规范化路径。规整不改变大小写。

## 接口/数据/行为契约

### 文件访问契约

- 存在性判断：文件存在返回真；目录存在但文件不存在返回假。
- 整体读取：返回完整字节内容；文件不存在返回失败。
- 流式读取：返回可分块读取的流；文件不存在返回失败。流内容与整体读取逐字节一致。
- 写入：目标目录不存在时自动创建；返回是否写入成功。
- 删除：目标不存在返回失败；连续删除同一目标不产生异常状态。
- 列目录：返回该目录下的文件路径集合；目录不存在返回空集合。
- 查询大小：返回文件字节数；文件不存在返回失败。

### 只读来源契约

内置只读来源允许存在性判断、整体读取、流式读取、列目录与查询大小；写入与删除一律返回失败且不产生副作用。

### 沙盒来源契约

沙盒来源在同一根目录下提供全部七项能力；写入自动创建中间目录；路径逃逸（规整后越出根目录）被拒绝并返回失败。

### 平台来源契约

平台来源把平台文件接口转换为七方法语义，接口调用失败转换为失败结论并附带平台错误描述。具体平台调用不内联在本类内，而是委托给平台桥接接口；本类只做语义转换与错误归一，不依赖任何平台 SDK，因此在无平台定义时仍可编译。具体桥接实现由平台适配切片提供，未启用任何平台条件编译时使用默认桥接，其能力一律返回不可用。

### 编辑器来源契约

编辑器来源按工程相对路径读取资源文件，只读；用于编辑器模拟模式下读取工程内资源。

### 根目录解析契约

- 内置根：随包目录下的框架子目录，编辑器下取工程内对应目录。
- 沙盒根：可写数据目录下的框架子目录；编辑器下取工程本地缓存目录。
- 两个根均按包名再分一级子目录，保证多包互不干扰。

### 解密挂载契约

解密接口输入密文字节与包名，输出明文字节；未挂载时原样返回。解密失败返回失败结论，与文件不存在可区分。

## 文件地图

| 文件 | 职责 |
|---|---|
| `Assets/NextAsset/Runtime/FileAccess/IFileAccess.cs` | 七方法文件访问接口与结果类型 |
| `Assets/NextAsset/Runtime/FileAccess/BuiltinFileAccess.cs` | 内置只读来源 |
| `Assets/NextAsset/Runtime/FileAccess/SandboxFileAccess.cs` | 沙盒可写来源与路径逃逸防护 |
| `Assets/NextAsset/Runtime/FileAccess/PlatformFileAccess.cs` | 平台接口来源：七方法语义转换与错误归一 |
| `Assets/NextAsset/Runtime/FileAccess/IPlatformBridge.cs` | 平台桥接接口：平台原生能力的窄抽象，由平台适配切片实现 |
| `Assets/NextAsset/Runtime/FileAccess/EditorFileAccess.cs` | 编辑器工程目录来源 |
| `Assets/NextAsset/Runtime/FileAccess/FileAccessFactory.cs` | 按运行模式装配来源组合 |
| `Assets/NextAsset/Runtime/FileAccess/FileRootResolver.cs` | 内置根、沙盒根与包子目录解析 |
| `Assets/NextAsset/Runtime/FileAccess/IBundleDecryptor.cs` | 包解密挂载点接口 |
| `Assets/NextAsset/Tests/EditMode/FileAccess/NextAsset.FileAccess.Tests.asmdef` | 测试程序集定义 |
| `Assets/NextAsset/Tests/EditMode/FileAccess/FileAccessContractTests.cs` | 七方法语义、只读拒绝、幂等删除、列目录语义 |
| `Assets/NextAsset/Tests/EditMode/FileAccess/StubFileAccess.cs` | 测试用内存来源替身 |
| `Assets/NextAsset/Tests/EditMode/FileAccess/DecryptAndPathTests.cs` | 解密挂载、路径规整与大小写保持 |

## 执行边界

- `allowed_paths`：`Assets/NextAsset/Runtime/FileAccess`、`Assets/NextAsset/Tests/EditMode/FileAccess`
- `depends_on`：`nextasset-foundation`
- `verification`：VS3 运行 FileAccess 的 EditMode 测试。
- 版本 2 变更：验证命令移除 `-quit`（Unity Test Framework 1.1.33 下 `-quit` 与 `-runTests` 互斥，编辑器会在测试执行前退出，导致退出码 0 但不执行任何测试、也不产出结果文件）。

## 需求与验收映射

| 需求/验收 | 契约 | 路径 | 验证 |
|---|---|---|---|
| REQ-1 | 文件访问契约 | `Assets/NextAsset/Runtime/FileAccess/IFileAccess.cs` | VS3 |
| REQ-2 | 文件访问契约 | `Assets/NextAsset/Runtime/FileAccess/IFileAccess.cs` | VS3 |
| AC-3 | 文件访问契约 | `Assets/NextAsset/Runtime/FileAccess/IFileAccess.cs` | VS3 |
| REQ-3 | 文件访问契约 | `Assets/NextAsset/Runtime/FileAccess/IFileAccess.cs` | VS3 |
| AC-2 | 文件访问契约 | `Assets/NextAsset/Tests/EditMode/FileAccess/FileAccessContractTests.cs` | VS3 |
| REQ-4 | 沙盒来源契约 | `Assets/NextAsset/Runtime/FileAccess/SandboxFileAccess.cs` | VS3 |
| AC-1 | 沙盒来源契约 | `Assets/NextAsset/Runtime/FileAccess/SandboxFileAccess.cs` | VS3 |
| AC-5 | 沙盒来源契约 | `Assets/NextAsset/Runtime/FileAccess/SandboxFileAccess.cs` | VS3 |
| REQ-5 | 文件访问契约 | `Assets/NextAsset/Runtime/FileAccess/SandboxFileAccess.cs` | VS3 |
| AC-6 | 文件访问契约 | `Assets/NextAsset/Runtime/FileAccess/FileAccessContractTests.cs` | VS3 |
| REQ-6 | 列目录语义 | `Assets/NextAsset/Runtime/FileAccess/IFileAccess.cs` | VS3 |
| AC-7 | 列目录语义 | `Assets/NextAsset/Runtime/FileAccess/FileAccessContractTests.cs` | VS3 |
| AC-8 | 列目录语义 | `Assets/NextAsset/Runtime/FileAccess/FileAccessContractTests.cs` | VS3 |
| REQ-7 | 四来源装配 | `Assets/NextAsset/Runtime/FileAccess/FileAccessFactory.cs` | VS3 |
| REQ-8 | 只读来源契约 | `Assets/NextAsset/Runtime/FileAccess/BuiltinFileAccess.cs` | VS3 |
| AC-4 | 只读来源契约 | `Assets/NextAsset/Runtime/FileAccess/BuiltinFileAccess.cs` | VS3 |
| REQ-9 | 沙盒来源契约 | `Assets/NextAsset/Runtime/FileAccess/SandboxFileAccess.cs` | VS3 |
| REQ-10 | 平台来源契约 | `Assets/NextAsset/Runtime/FileAccess/IPlatformBridge.cs` | VS3 |
| REQ-11 | 根目录解析契约 | `Assets/NextAsset/Runtime/FileAccess/FileRootResolver.cs` | VS3 |
| REQ-12 | 解密挂载契约 | `Assets/NextAsset/Runtime/FileAccess/IBundleDecryptor.cs` | VS3 |
| AC-10 | 解密挂载契约 | `Assets/NextAsset/Runtime/FileAccess/IBundleDecryptor.cs` | VS3 |
| REQ-13 | 路径规整契约 | `Assets/NextAsset/Runtime/FileAccess/IFileAccess.cs` | VS3 |
| AC-11 | 路径规整契约 | `Assets/NextAsset/Tests/EditMode/FileAccess/DecryptAndPathTests.cs` | VS3 |
| AC-12 | 路径规整契约 | `Assets/NextAsset/Tests/EditMode/FileAccess/DecryptAndPathTests.cs` | VS3 |
| AC-9 | 编辑器来源契约 | `Assets/NextAsset/Runtime/FileAccess/EditorFileAccess.cs` | VS3 |

## 回归风险

- 沙盒根目录与包子目录规则一旦确定，缓存与下载切片的存储布局即固定；改动会导致既有用户缓存失效。观察方式：根目录解析测试与真机升级路径。
- 只读来源拒绝写入是安全边界，测试必须覆盖，避免后续为「方便」放开。
- 路径规整的顺序（先规整再做逃逸判断）不可颠倒，否则逃逸防护可被绕过。