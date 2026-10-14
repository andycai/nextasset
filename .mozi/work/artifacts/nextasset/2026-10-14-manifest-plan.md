---
artifact_type: plan
feature_id: nextasset-manifest
version: 1
status: derived
design: .mozi/work/artifacts/nextasset/2026-10-14-manifest-design.md
design_version: 1
---

# 计划：Manifest（清单格式、寻址与版本文件）

## 任务单元序列

### T-01 定义清单数据模型

- 目标：建立资源条目、包条目与清单容器结构。
- 前置依赖：foundation 计划 T-01。
- 范围：`Assets/NextAsset/Runtime/Manifest/AssetEntry.cs`、`Assets/NextAsset/Runtime/Manifest/BundleEntry.cs`、`Assets/NextAsset/Runtime/Manifest/PackageManifest.cs`。
- 做法：资源条目含寻址键、所属包下标、包内加载名、依赖包下标数组；包条目含包名、文件哈希、文件大小、主资源寻址键数组、标签数组；清单容器含格式版本、包名、包版本、资源数组、包数组；容器提供建立三张索引的方法。
- 完成定义 DoD：构造一份含两条资源与一个包的清单对象，三张索引查询分别命中且结果与源数据一致（AC-8）。
- 验证：VS2，由 ManifestRoundTripTests 断言。

### T-02 实现清单二进制写入

- 目标：把清单对象按固定字段序写入字节序列。
- 前置依赖：T-01。
- 范围：`Assets/NextAsset/Runtime/Manifest/ManifestSerializer.cs`。
- 做法：复用基础工具的写入器；字段顺序固定为格式版本、包名、包版本、资源数、逐条资源、包数、逐条包；整数使用定长编码，字符串与数组使用长度前缀；不写入资源工程路径与资源标识。
- 完成定义 DoD：写入后的字节序列中不出现资源工程路径字符串（AC-9）；同一对象重复写入得到字节相等的两次结果。
- 验证：VS2，由 ManifestRoundTripTests 与 IntegrityAndDecryptTests 断言。

### T-03 实现清单二进制读取与失败路径

- 目标：按同一字段序读回清单，任何越界或版本不支持都返回失败。
- 前置依赖：T-02。
- 范围：`Assets/NextAsset/Runtime/Manifest/ManifestDeserializer.cs`。
- 做法：持有读取器逐字段消费；首个字段读格式版本，高于当前支持版本立即失败；每次读取校验剩余长度；字段缺失或长度不符返回失败且不构造部分填充对象；成功后建立三张索引。
- 完成定义 DoD：正常字节序列读回与原对象语义相等（AC-1、AC-12）；截断到任意长度均返回失败（AC-12）；格式版本改为更高值时返回失败并给出可区分描述（AC-4）。
- 验证：VS2，由 ManifestRoundTripTests 断言。

### T-04 实现完整性校验与读取选项

- 目标：读取前可按 CRC32 校验字节序列，且校验可关闭、解密可挂载。
- 前置依赖：T-03。
- 范围：`Assets/NextAsset/Runtime/Manifest/ManifestReadOptions.cs`、`Assets/NextAsset/Runtime/Manifest/IntegrityCheck.cs`、`Assets/NextAsset/Runtime/Manifest/IManifestDecryptor.cs`。
- 做法：读取选项含是否校验、是否解密与解密器引用；解密在字节层先执行，校验针对解密后的明文字节执行，先比对再解析；未挂载解密器时按原样返回；解密失败与校验失败给出可区分的错误描述。
- 完成定义 DoD：篡改一个字节且开启校验时读取失败且不返回清单对象（AC-2）；关闭校验后同一未篡改序列读取成功（AC-3）；挂载解密器后加密序列可读、未挂载时同序列失败（AC-11）。
- 验证：VS2，由 IntegrityAndDecryptTests 断言。

### T-05 实现三种寻址规则

- 目标：由资源工程路径按规则生成寻址键。
- 前置依赖：T-01。
- 范围：`Assets/NextAsset/Runtime/Manifest/AddressRules.cs`。
- 做法：实现去扩展名相对路径、前缀重写、显式映射三种求值；求值顺序为显式映射优先、其次前缀重写、最后去扩展名相对路径；全部结果统一转小写。
- 完成定义 DoD：三种规则各自求值符合定义；同时配置显式映射与自动规则且冲突时以显式映射为准（AC-7）；输出中不出现大写字母（AC-5、AC-6）。
- 验证：VS2，由 AddressRuleTests 断言。

### T-06 实现寻址冲突检测

- 目标：同一批资源出现重复寻址键时判定冲突并可定位。
- 前置依赖：T-05。
- 范围：`Assets/NextAsset/Runtime/Manifest/AddressConflictChecker.cs`。
- 做法：对一批寻址键做去重统计，收集重复键及其来源资源路径，返回冲突列表；无冲突时返回空列表。
- 完成定义 DoD：两条不同资源小写化后同键时返回非空冲突列表且包含该键（AC-5）；全部唯一时返回空列表。
- 验证：VS2，由 AddressRuleTests 断言。

### T-07 实现版本记录与包哈希文件读写

- 目标：提供版本记录与包哈希文件的单行读写，并区分缺失。
- 前置依赖：T-01。
- 范围：`Assets/NextAsset/Runtime/Manifest/PackageVersionFile.cs`。
- 做法：写入覆盖既有内容为单行文本；读取时文件缺失返回未找到结论，内容为空返回失败；同时提供包哈希文件同语义读写。
- 完成定义 DoD：写入后读回值一致；删除文件后读取返回未找到（AC-10）；空文件读取返回失败。
- 验证：VS2，由 VersionFileTests 断言。

### T-08 建立清单测试程序集并覆盖全部验收条件

- 目标：把 AC-1 至 AC-12 落成可运行测试。
- 前置依赖：T-07。
- 范围：`Assets/NextAsset/Tests/EditMode/Manifest`。
- 做法：新建 `Assets/NextAsset/Tests/EditMode/Manifest/NextAsset.Manifest.Tests.asmdef` 引用运行时程序集与测试框架；实现 `ManifestRoundTripTests.cs`、`AddressRuleTests.cs`、`IntegrityAndDecryptTests.cs`、`VersionFileTests.cs`；测试数据包含中文名与深层目录路径。
- 完成定义 DoD：VS2 运行结果为全部测试通过且失败数为 0；AC-1 至 AC-12 每条至少有一个断言。
- 验证：VS2。