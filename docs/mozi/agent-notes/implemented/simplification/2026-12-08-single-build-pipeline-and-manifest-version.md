# Agent Note: 默认管线换成 SBP，清单只保留一个版本

Status: implemented

## 问题

报告 `.mozi/reports/2026-12-08-perf-and-slim.md` 的两条建议各自砍掉一层长期维护面：构建工具链的两条真机写出口默认指向内置 `AssetBundle` 管线（产出 `.manifest` 边车，需要额外的清理代码），清单格式同时支持 v1..v4 四个版本（读取端按版本号分叉，序列化端按版本写出不同布局）。

## 决策

**两条真机管线都保留，`ScriptableBundle` 成为默认。** `BuildPipelineCatalog.DefaultName = ScriptableBundleName`，`s_Names` 顺序为 `ScriptableBundle / AssetBundle / EditorSimulate`。内置 `AssetBundle` 留作对比与回退（`PipelineName` 仍可显式选择），不为它保留文档主业位置。

**`com.unity.scriptablebuildpipeline` 统一到 1.21.25**，并补进 `Assets/NextAsset/package.json` 的 dependencies：`NextAsset.Editor.Build` 的 asmdef 早就引用 `Unity.ScriptableBuildPipeline`，缺这条声明时以包形式安装会编译失败。

**清单只保留一个版本。** 删掉 `MinSupportedFormatVersion` 与读取端按版本号分叉的分支（v1 缺命名样式与 CRC 的补齐、v1/v2 缺包内加载键的补齐）。读取端只接受 `CurrentFormatVersion`，序列化端只写这一种布局。版本守卫在 `PackageManifest` 构造函数（主路径，非法状态造不出来），`ManifestSerializer.ToBytes` 作为公有 API 入口再拦一次（兜底）。

**v4 末尾的原生文件段继续容忍。** 该字段写端恒 0，但 [2026-11-04 的移除记录](2026-11-04-drop-raw-file-delivery.md) 已定下「读到条目就丢弃、不判格式错误」：同版本号下确有带条目的历史产物，而条目本身已无任何读路径。段落布局由移除前的写端锚定（`git show 182e9c4^:Assets/NextAsset/Runtime/Manifest/ManifestSerializer.cs`：`int32 计数 + (string 寻址键, string 文件名, int64 大小, uint32 CRC32) × N`）。单一版本化不取消这条容忍——它按布局读，不按版本号分叉。

## 曾考虑的替代方案

**只留 SBP，删掉内置管线与模拟管线的写出口。** `AssetBundle` 是唯一能对照 SBP 差异的参照物，也是 SBP 在目标平台出问题时的回退路径；删除它会让「两条管线产出一致」这类守卫失去比较对象。落选原因：收益是少一条可选值，代价是失去回退。

**保留 v1..v3 的读取兼容。** 兼容分支的成本不在字节层面，而在每个字段都要维护「旧版怎么补」，且每条补齐路径都需要自己的用例；清单是构建产物而非外部输入，一次全量重建就能把存量统一到当前版本。落选原因：维护面与真实收益不成比例。例外是 v4 末尾的原生文件段——它不涉及字段补齐，只是读掉一段无读路径的旧数据，保留它比让同版本号的历史产物报错便宜。

**把清单版本抬到 5 并顺手删掉末尾的原生文件计数位。** 抬版本号的效果与「拒收旧版本」相同，但会让所有已发布的清单失效且没有换来任何读取简化。落选原因：同样的效果，更大的代价。

## 后果

- 好处：读取端不再有版本分叉，字段布局与校验一对一；默认管线换成 SBP 后不再产 `.manifest` 边车，清理逻辑的触发面收窄。
- 代价：升级到本次版本后，v1..v3 清单必须重新构建才能加载；这是有意的破坏性变更，由 `ManifestDeserializer_RejectsLegacyVersions`（`Assets/NextAsset/Tests/Editor/BuildToolchain/BuildPipelineTests.cs`）钉住。

## 验收证据（2026-12-08）

- 命令（父级 worktree 与独立 worktree 各跑一次，均 `exit=0`、`error CS` 计数 0）：`Unity -batchmode -nographics -projectPath <worktree> -runTests -testPlatform EditMode -testResults /tmp/<name>.xml`。
- 结果：`.worktrees/perf-and-slim`（`HEAD=c07775e`）355/349/0；`.worktrees/verify-fc43231`（detached `185a7d5`，冷导入）355/349/0。跳过 6 条均为既有 `[Ignore]` 人工验收项。
- 红→绿证据：`fc43231` 之前 355/347/2（仅两条新用例红，SBP 确定性用例本来就绿）。
- 缺口：验收角色（`evidence-auditor`）本次没有 shell 工具，未自行运行命令；上面的独立 worktree 验证由父级执行。
- 约束：构建切片、下载切片与加载切片都以 SBP 为默认路径验证；要回退到内置管线时必须显式选择 `PipelineName`。
