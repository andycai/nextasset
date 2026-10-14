---
artifact_type: plan
feature_id: nextasset-file-access
version: 1
status: derived
design: .mozi/work/artifacts/nextasset/2026-10-14-file-access-design.md
design_version: 1
---

# 计划：FileAccess（统一文件访问层与包解密挂载点）

## 任务单元序列

### T-01 定义文件访问接口与结果类型

- 目标：以七方法接口统一四种来源的语义。
- 前置依赖：foundation 计划 T-01。
- 范围：`Assets/NextAsset/Runtime/FileAccess/IFileAccess.cs`。
- 做法：接口定义存在性判断、整体读取、流式读取、写入、删除、列目录、查询大小共七项；读取与查询返回带成功标志与数据的结果类型；接口入口内部先调用路径规整。
- 完成定义 DoD：接口可被至少一个实现类实现且工程编译通过；列目录对一个不存在的目录返回空结果（AC-7）。
- 验证：VS3，前置编译通过。

### T-02 实现内置只读来源

- 目标：从随包只读目录读取文件，并拒绝一切写入与删除。
- 前置依赖：T-01。
- 范围：`Assets/NextAsset/Runtime/FileAccess/BuiltinFileAccess.cs`。
- 做法：基于文件系统读取实现存在性、整体读取、流式读取、列目录、查询大小；写入与删除直接返回失败且不产生副作用；不存在的文件返回失败结论。
- 完成定义 DoD：读取已存在文件内容一致；整体读取与流式分块读取内容逐字节相等（AC-2）；读取不存在的文件返回失败且不抛异常（AC-3）；写入与删除均返回失败且目标目录内容不变（AC-4）；列目录结果与实际文件集合一致且不含子目录内容（AC-8）。
- 验证：VS3，由 FileAccessContractTests 断言。

### T-03 实现沙盒可写来源与逃逸防护

- 目标：在沙盒根目录下提供全部七项能力，并拒绝越出根目录的路径。
- 前置依赖：T-01。
- 范围：`Assets/NextAsset/Runtime/FileAccess/SandboxFileAccess.cs`。
- 做法：写入自动创建中间目录；删除对不存在目标返回失败但不抛异常且可重复调用；路径规整后与根目录拼接再判断是否仍位于根目录内，越出时拒绝并返回失败。
- 完成定义 DoD：写入多层子路径成功且随后可读，读回内容与写入逐字节相等（AC-1、AC-5）；连续删除同一文件两次均不抛异常（AC-6）；含相对片段试图越出根的路径被拒绝；混用分隔符书写同一路径解析到同一文件（AC-11）；混合大小写文件名按原样写入并按原样读回（AC-12）。
- 验证：VS3，由 FileAccessContractTests 与 DecryptAndPathTests 断言。

### T-04 定义平台桥接接口并实现平台来源

- 目标：让平台来源零平台 SDK 依赖，同时具备七方法语义。
- 前置依赖：T-03。
- 范围：`Assets/NextAsset/Runtime/FileAccess/PlatformFileAccess.cs`、`Assets/NextAsset/Runtime/FileAccess/IPlatformBridge.cs`。
- 做法：定义桥接接口，含存在性、读字节、写字节、删文件、列目录、查询大小、发起网络请求、查询进度、取消请求；平台来源把七方法调用翻译为桥接调用，把桥接失败归一为失败结论并附加描述；本类不得引用任何平台 SDK 符号。
- 完成定义 DoD：在未启用任何平台条件编译时工程编译通过；使用测试替身桥接时七方法语义与沙盒来源一致。
- 验证：VS3，由 FileAccessContractTests 与 StubFileAccess 断言。

### T-05 实现编辑器工程目录来源

- 目标：按工程相对路径读取资源文件。
- 前置依赖：T-01。
- 范围：`Assets/NextAsset/Runtime/FileAccess/EditorFileAccess.cs`。
- 做法：把工程相对路径解析到工程根目录下的物理路径后读取；只读，写入与删除返回失败；读取内容与磁盘内容一致。
- 完成定义 DoD：读取一个已知工程文件，内容与磁盘一致；写入返回失败（AC-9）。
- 验证：VS3，由 FileAccessContractTests 断言。

### T-06 实现根目录解析与来源装配

- 目标：按运行环境解析内置根与沙盒根，并按运行模式装配来源组合。
- 前置依赖：T-05。
- 范围：`Assets/NextAsset/Runtime/FileAccess/FileRootResolver.cs`、`Assets/NextAsset/Runtime/FileAccess/FileAccessFactory.cs`。
- 做法：内置根取随包目录下框架子目录、编辑器下取工程内对应目录；沙盒根取可写数据目录下框架子目录、编辑器下取工程本地缓存目录；两者均再按包名分一级子目录；工厂按编辑器模拟、离线、联机三种模式返回相应来源组合。
- 完成定义 DoD：两个根路径包含包名子目录且互不相同；工厂对三种模式分别返回非空来源且组合符合定义。
- 验证：VS3，由 FileAccessContractTests 断言。

### T-07 实现包解密挂载点

- 目标：整体读取与流式读取在挂载后返回明文，未挂载返回原样。
- 前置依赖：T-06。
- 范围：`Assets/NextAsset/Runtime/FileAccess/IBundleDecryptor.cs`、`Assets/NextAsset/Runtime/FileAccess/SandboxFileAccess.cs`。
- 做法：定义解密接口输入密文字节与包名、输出明文字节；在两个读取路径的出口统一施加解密；解密失败返回失败结论且与文件不存在可区分；写入路径不加密。
- 完成定义 DoD：挂载测试解密器后读取按对应方式变换过的文件得到原文；未挂载时读取同一文件得到变换后的原样（AC-10）。
- 验证：VS3，由 DecryptAndPathTests 断言。

### T-08 建立文件访问测试程序集并覆盖全部验收条件

- 目标：把 AC-1 至 AC-12 落成可运行测试。
- 前置依赖：T-07。
- 范围：`Assets/NextAsset/Tests/EditMode/FileAccess`。
- 做法：新建 `Assets/NextAsset/Tests/EditMode/FileAccess/NextAsset.FileAccess.Tests.asmdef`；实现 `FileAccessContractTests.cs`、`StubFileAccess.cs`、`DecryptAndPathTests.cs`；测试使用临时目录作为沙盒根，用后清理。
- 完成定义 DoD：VS3 运行结果为全部测试通过且失败数为 0；AC-1 至 AC-12 每条至少有一个断言；测试结束后临时目录无残留。
- 验证：VS3。