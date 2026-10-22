---
artifact_type: design
feature_id: nextasset-manifest
version: 4
status: approved
approved_at: 2026-10-14T14:32:56Z
frd: .mozi/work/artifacts/nextasset/2026-10-14-manifest-frd.md
frd_version: 1
depends_on:
  - nextasset-foundation
allowed_paths:
  - Assets/NextAsset/Runtime/Manifest
  - Assets/NextAsset/Tests/EditMode/Manifest
verification:
  - `"/Applications/Unity/Unity.app/Contents/MacOS/Unity" -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode -testFilter NextAsset.Manifest -testResults "$PWD/Logs/manifest-editmode.xml" -logFile "$PWD/Logs/manifest-editmode.log"`
---

# 设计：Manifest（清单格式、寻址与版本文件）

## 上游引用

- FRD：`.mozi/work/artifacts/nextasset/2026-10-14-manifest-frd.md`（版本 1）
- 切片标识：`nextasset-manifest`
- 前置设计：`nextasset-foundation`

## 架构决策

### 决策 1：单一二进制格式，显式字段序

清单按固定字段顺序写入，读取端按同一顺序消费，任何字段缺失或长度不足即判定失败。格式首字段为格式版本，读取到高于当前支持的版本时立即失败。

- **否决：文本格式**。运行时需要解析速度与紧凑体积，且业务不需要直接读清单。
- **否决：反射式序列化**。字段顺序与版本兼容不可控。

### 决策 2：条目按整数标识互相引用

资源条目引用所属包与依赖包时使用整数下标，包条目在清单中按索引连续排列。读取完成后一次性建立三张索引表，运行时不再做线性查找。

- **否决：条目内嵌字符串包名**。资源条目数量远大于包数量，字符串重复会显著放大清单体积。

### 决策 3：寻址键与资源路径分离，真机清单不携带路径

清单中的每条资源只保留对外寻址键、所属包下标、包内加载名与依赖包下标。资源工程路径与资源标识仅出现在编辑器模拟清单中（由构建切片产出，复用同一模型的不同字段集合）。

- **否决：真机清单同时保留路径与寻址键**。路径字段在运行时无用途，却会显著增加首包体积。

### 决策 4：寻址规则在构建期求值，运行期只做小写归一

寻址键由构建期按规则生成并写入清单。运行期查询时仅把输入键归一为小写后查表，不做重写规则求值。

### 决策 5：完整性校验与解密是两个独立挂载点

解密发生在字节层，先于解析；完整性校验发生在解析之前、解密之后（校验对象是明文清单的字节序列）。默认启用校验，可通过读取选项关闭。

- **否决：把校验放在解析之后**。解析失败与校验失败将无法区分。

## 接口/数据/行为契约

### 清单数据结构

清单包含：格式版本、包名、包版本、资源条目数组、包条目数组。

资源条目字段：寻址键、所属包下标、包内加载名、依赖包下标数组。

包条目字段：包名、文件哈希、文件大小、包内主资源寻址键数组、标签数组。
- 包产物文件名由包名派生：构建期以包名作为产物文件名写出，不附加扩展名；运行时与下载均以包名定位包文件。因此「文件名」不是清单中的独立字段，而是已存储的包名的确定性函数，满足 FRD REQ-2 对包文件名可被描述的要求。
- 包条目的「文件哈希」算法口径统一为 CRC32（与 foundation 切片的 `CRC32` 工具一致），以 8 位小写十六进制文本写入，校验端按大小写不敏感比较；构建、下载、加载三个切片共用这一口径。选择 CRC32 的理由：满足「可检出传输损坏」的验收要求，算法已在 foundation 切片实现、无新增代码，且在小游戏平台上无加密库可用性风险。

清单不包含构建时间、构建机信息等非运行期必需字段。

### 序列化契约

- 字符串使用长度前缀写入，读取端按长度切片。
- 整数使用定长编码，数组使用长度前缀加元素序列。
- 写入与读取共用同一字节序约定。
- 读取过程中任何越界或长度不符必须返回失败结论，不得返回部分填充的对象。

### 完整性校验契约

校验对象为清单明文字节序列，算法为 CRC32，期望值由构建期写入清单尾部头部字段。开启校验时先比对再解析；比对不通过返回失败且不产生清单对象。关闭校验时跳过比对。

### 解密挂载契约

解密挂载点为接口：输入密文字节与包名，输出明文字节；返回失败表示解密失败。未挂载时按原样返回输入字节。解密失败与校验失败必须给出可区分的错误描述。

### 寻址契约

- 输入：资源工程路径、所属收集规则、可选显式映射。
- 输出：寻址键。
- 规则求值顺序：显式映射优先，其次文件夹前缀重写，最后去扩展名相对路径。
- 求值结果统一转为小写。
- 同一批资源的输出中若出现重复键，构建期判定为冲突并失败。

### 运行时索引契约

清单对象在解析完成后建立三张索引：寻址键到资源条目、包名到包条目、包标识到包条目。包标识为包在清单中的稳定字符串，默认等于包名。查询不存在的键返回空而不是抛出异常。

### 版本文件契约

版本记录为单行文本，内容为版本号；写入时覆盖已有内容。读取时若文件缺失返回未找到。包哈希文件为单行文本，内容为包版本哈希；同样遵循缺失返回未找到的语义。

## 文件地图

| 文件 | 职责 |
|---|---|
| `Assets/NextAsset/Runtime/Manifest/PackageManifest.cs` | 清单模型与三张运行时索引的建立 |
| `Assets/NextAsset/Runtime/Manifest/AssetEntry.cs` | 资源条目数据结构 |
| `Assets/NextAsset/Runtime/Manifest/BundleEntry.cs` | 包条目数据结构 |
| `Assets/NextAsset/Runtime/Manifest/ManifestSerializer.cs` | 清单二进制写入 |
| `Assets/NextAsset/Runtime/Manifest/ManifestDeserializer.cs` | 清单二进制读取与失败路径 |
| `Assets/NextAsset/Runtime/Manifest/ManifestReadOptions.cs` | 读取选项：是否校验、是否解密、解密挂载点 |
| `Assets/NextAsset/Runtime/Manifest/IntegrityCheck.cs` | 清单完整性校验逻辑，复用基础工具中的 CRC32 |
| `Assets/NextAsset/Runtime/Manifest/IManifestDecryptor.cs` | 清单解密挂载点接口 |
| `Assets/NextAsset/Runtime/Manifest/AddressRules.cs` | 三种寻址规则的求值与优先级 |
| `Assets/NextAsset/Runtime/Manifest/AddressConflictChecker.cs` | 寻址冲突检测 |
| `Assets/NextAsset/Runtime/Manifest/PackageVersionFile.cs` | 版本记录与包哈希文件的读写 |
| `Assets/NextAsset/Tests/EditMode/Manifest/NextAsset.Manifest.Tests.asmdef` | 测试程序集定义 |
| `Assets/NextAsset/Tests/EditMode/Manifest/ManifestRoundTripTests.cs` | 往返一致、格式版本、字段缺失与越界失败路径 |
| `Assets/NextAsset/Tests/EditMode/Manifest/AddressRuleTests.cs` | 小写化、前缀重写、显式映射优先、冲突检测 |
| `Assets/NextAsset/Tests/EditMode/Manifest/IntegrityAndDecryptTests.cs` | 篡改检测、关闭校验、解密挂载与失败区分 |
| `Assets/NextAsset/Tests/EditMode/Manifest/VersionFileTests.cs` | 版本记录读写与缺失语义 |

## 执行边界

- `allowed_paths`：`Assets/NextAsset/Runtime/Manifest`、`Assets/NextAsset/Tests/EditMode/Manifest`
- `depends_on`：`nextasset-foundation`
- `verification`：VS2 运行 Manifest 的 EditMode 测试。
- 版本 4 变更：规定包条目文件哈希使用 CRC32 小写八位十六进制，作为构建、下载与加载的跨切片统一口径。
- 版本 3 变更：显式规定包产物文件名等于包名（不含扩展名），清单不再需要独立的「文件名」字段；本切片与下载、加载切片共用这一约定。
- 版本 2 变更：验证命令移除 `-quit`（Unity Test Framework 1.1.33 下 `-quit` 与 `-runTests` 互斥，编辑器会在测试执行前退出，导致退出码 0 但不执行任何测试、也不产出结果文件）。

## 需求与验收映射

| 需求/验收 | 契约 | 路径 | 验证 |
|---|---|---|---|
| REQ-1 | 清单数据结构 | `Assets/NextAsset/Runtime/Manifest/AssetEntry.cs` | VS2 |
| AC-1 | 清单数据结构与序列化契约 | `Assets/NextAsset/Runtime/Manifest/ManifestSerializer.cs` | VS2 |
| REQ-2 | 清单数据结构 | `Assets/NextAsset/Runtime/Manifest/BundleEntry.cs` | VS2 |
| AC-8 | 运行时索引契约 | `Assets/NextAsset/Runtime/Manifest/PackageManifest.cs` | VS2 |
| REQ-3 | 序列化契约 | `Assets/NextAsset/Runtime/Manifest/ManifestDeserializer.cs` | VS2 |
| REQ-4 | 序列化契约与格式版本 | `Assets/NextAsset/Runtime/Manifest/ManifestDeserializer.cs` | VS2 |
| AC-4 | 序列化契约与格式版本 | `Assets/NextAsset/Runtime/Manifest/ManifestDeserializer.cs` | VS2 |
| REQ-5 | 完整性校验契约 | `Assets/NextAsset/Runtime/Manifest/IntegrityCheck.cs` | VS2 |
| AC-2 | 完整性校验契约 | `Assets/NextAsset/Runtime/Manifest/IntegrityCheck.cs` | VS2 |
| REQ-6 | 完整性校验契约 | `Assets/NextAsset/Runtime/Manifest/ManifestReadOptions.cs` | VS2 |
| AC-3 | 完整性校验契约 | `Assets/NextAsset/Runtime/Manifest/ManifestReadOptions.cs` | VS2 |
| REQ-7 | 解密挂载契约 | `Assets/NextAsset/Runtime/Manifest/IManifestDecryptor.cs` | VS2 |
| AC-11 | 解密挂载契约 | `Assets/NextAsset/Runtime/Manifest/IManifestDecryptor.cs` | VS2 |
| REQ-8 | 寻址契约 | `Assets/NextAsset/Runtime/Manifest/AddressRules.cs` | VS2 |
| AC-5 | 寻址契约 | `Assets/NextAsset/Runtime/Manifest/AddressConflictChecker.cs` | VS2 |
| REQ-9 | 寻址契约 | `Assets/NextAsset/Runtime/Manifest/AddressRules.cs` | VS2 |
| AC-6 | 寻址契约 | `Assets/NextAsset/Runtime/Manifest/AddressRules.cs` | VS2 |
| REQ-10 | 寻址契约 | `Assets/NextAsset/Runtime/Manifest/AddressRules.cs` | VS2 |
| AC-7 | 寻址契约 | `Assets/NextAsset/Runtime/Manifest/AddressRules.cs` | VS2 |
| REQ-11 | 寻址契约 | `Assets/NextAsset/Runtime/Manifest/AddressConflictChecker.cs` | VS2 |
| REQ-12 | 运行时索引契约 | `Assets/NextAsset/Runtime/Manifest/PackageManifest.cs` | VS2 |
| REQ-13 | 真机清单字段裁剪 | `Assets/NextAsset/Runtime/Manifest/ManifestSerializer.cs` | VS2 |
| AC-9 | 真机清单字段裁剪 | `Assets/NextAsset/Runtime/Manifest/ManifestSerializer.cs` | VS2 |
| REQ-14 | 版本文件契约 | `Assets/NextAsset/Runtime/Manifest/PackageVersionFile.cs` | VS2 |
| AC-10 | 版本文件契约 | `Assets/NextAsset/Runtime/Manifest/PackageVersionFile.cs` | VS2 |
| AC-12 | 序列化契约失败路径 | `Assets/NextAsset/Runtime/Manifest/ManifestDeserializer.cs` | VS2 |

## 回归风险

- 依赖基础工具的字节序与字符串编码约定；若基础切片的读写工具语义变化，本切片的往返一致性会被破坏。观察方式：往返测试。
- 清单字段集合一旦确定即成为构建产物契约；构建切片与加载切片均按此消费。任何字段增删都需要递增格式版本并同步两处。
- 编辑器模拟清单复用同一模型但字段集合不同，改动时需同时核对真机清单不含路径字段的断言。