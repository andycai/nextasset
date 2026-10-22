# 编排记录：NextAsset 七切片多计划 Build

本文件是 `mozi-build` 本次多计划编排的过程记录（过程产物，不受设计 `allowed_paths` 约束，也不计入 `changed_files`）。

## 输入与基线

- 输入：7 份 `approved` 的 FRD 与设计、7 份 `status: derived` 的计划，全部通过 `delivery_contracts.py ready`（exit 0）。
- 编排前仓库是全新的 Unity 2022.3.60f1 + URP 工程，无任何提交。基线提交 `7bf9222`（脚手架与计划产物入库，含新增 `.gitignore`）。
- 执行适配器：未使用 herdr。本次最初误用 herdr（`HERDR_ENV=1` 只说明会话运行在 herdr pane 内，不代表用户要求 herdr 驱动任务），已停止并清理自建 worktree 与 worker，改用会话工作区内的 `.worktrees/` 隔离与 DSH 子代理。该纠错已记入 `.mozi/knowledge/lessons/5-workflow-preferences.md`。

## 批次与依赖

按 `depends_on` 与 `allowed_paths` 分批，实际每批 1-2 份，未超过并发上限 3：

| 批次 | 切片 | 隔离分支 | base_commit |
|---|---|---|---|
| 1 | foundation | na/s1-foundation | 7bf9222 |
| 2 | manifest、file-access | na/s2-manifest、na/s3-file-access | 8403d32 |
| 3 | build-toolchain、download-system | na/s4-build-toolchain、na/s6-download-system | 9d7222a |
| 4 | platform-adapters、loading-runtime | na/s7-platform-adapters、na/s5-loading-runtime | c8f87e7 / 7b8bbfa |

路径冲突检查：七份设计的 `allowed_paths` 两两不重叠（`Runtime/EditorBridge` 属 build-toolchain，`Runtime/Platforms` 属 platform-adapters），无冲突，未回到规划修订。

## 集成映射（worker 技术提交 → main）

| 切片 | worker commit | main commit |
|---|---|---|
| foundation | ce3a75e | c0cf963（+ 7cc749d / meta） |
| manifest | 6002c363 | 1c4577c |
| file-access | 04ce9a12 | 9d7222a |
| download-system | 811d5b8e | ab574a0 |
| build-toolchain | 55df413、b9286da | 39264b0、aeeb062（+ 9d47747，编排启用跨切片测试） |
| platform-adapters | a934ac6 | 7b8bbfa |
| loading-runtime | 4268e37、b801fa9 | df2e421、c2ad488（+ fb211a2 meta） |

集成为 `git cherry-pick`。这些是集成级技术提交，最终逻辑提交由后续阶段决定，本记录不代替提交阶段。

## 核验结论（逐份）

每份 BuildResult 均通过 `delivery_contracts.py build-result <design> <result>`（输出 ok:true / issues:[]），且不存在未解决 P0-P2、未超过周期上限、changed_files 全部落在设计 allowed_paths 内。

| 切片 | status | changed_files | 验收 | 设计验证命令 | TDD | 周期 |
|---|---|---|---|---|---|---|
| foundation | passed | 17 | 16/16 | 2/2 全 exit 0 | required（红 4 例失败 → 绿 38/38） | 3/3 |
| manifest | passed | 16 | 12/12 | 1/1 exit 0 | required（红 13 失败 → 绿 18/18） | 1/3 |
| file-access | passed | 13 | 12/12 | 1/1 exit 0 | required（红 18 失败 → 绿 19/19） | 1/3 |
| download-system | passed | 16 | 18/18 | 2/2 全 exit 0 | required（红 16 失败 → 绿 17/17、PlayMode 2/2） | 2/3 |
| build-toolchain | passed | 24 | 14/14 | 2/2 全 exit 0 | required（红 7 失败 → 绿 26/26） | 3/3 |
| platform-adapters | passed（含 6 条待验收） | 7 | 9/9（其中 6 条待验收） | 1/1 exit 0 | required（红 3 失败 → 绿 3 通过 6 跳过） | 1/3 |
| loading-runtime | passed | 23 | 19/19 | 2/2 全 exit 0 | required（红灯 3 例失败 → 绿 EditMode 15/15、PlayMode 4/4） | 5/5 |

## 编排期裁决（跨切片缺陷与设计升版）

以下问题由编排核验发现。它们的共同特征是：每份切片内部自洽，只在集成时暴露，因此按「改设计 + 补机械断言」处理，而不是就地打补丁。

1. 验证命令静默空跑（全部 7 份设计 v1 → v2）：`-runTests` 与 `-quit` 在 Unity 2022 + Test Framework 1.1.33 下互斥，退出码 0 但不执行任何测试、也不产出结果 XML。实测：原样命令 exit 0 且无 XML；去掉 `-quit` 后 38/38 通过。已移除全部 9 条命令中的 `-quit`，计划版本同步升版。
2. 哈希口径不一致（P1；manifest 设计 v3 → v4，build-toolchain 设计 v2 → v3）：构建期用 SHA-256 写 `BundleEntry.FileHash`，下载期用 CRC32 校验同一字段，会让每个包在下载校验阶段必然失败。裁决统一为 CRC32 小写八位十六进制。
3. 包名不是安全单段名（P1；同上升版）：每资源一包把含 `/` 的资源路径直接当包名，而设计规定「包产物文件名等于包名」，下载按包名找不到文件。改为把 `/` 替换为 `_`（保留扩展名防同目录撞名），并新增包名合法性校验与跨包重名检测。
4. 平台目录写错（P1；build-toolchain 设计 v3 → v4）：行数门禁统计 `Runtime/Platform`（单数）而设计规定 `Runtime/Platforms`（复数），导致 platform 恒为 0、平台代码被计入 core、800 行上限永不生效。已修正目录并新增 `--self-test` 证明归属关系。
5. 桥接契约重复定义（S3 与 S7 冲突；platform-adapters 设计 v2 → v3）：接口与默认实现在 file-access 切片（`Runtime/FileAccess/IPlatformBridge.cs`）；S7 只负责选择逻辑与三个平台实现，删除重复的 `PlatformBridge.cs` 与 `DefaultPlatformBridge.cs`，并要求把选择结果接入 `FileAccessFactory.Create`。
6. 跨切片契约机械化：启用 worker 以 `.disabled` 后缀交付的 `DownloadHashContractTests.cs`（直接引用 `NextAsset.Download.DownloadHash.Compute` 断言构建期 FileHash），使口径漂移在测试阶段失败。由编排在下载切片集成后落盘并运行。

## 编排期实施降级（loading-runtime）

loading-runtime 切片由编排代理自行实施：四次委派尝试全部失败（两次上下文耗尽、两次长时间零产出）。该切片的 BuildResult `review` 字段因此是实施者自审而非独立审查，构成审查门禁降级，已写入其 `deviations` 与 `residual_risks`，需在收尾阶段补一次独立审查。**编排期间还发现并修复了一处真实实现缺陷**：依赖包只做了优先级继承却从未被加载，真实设备上目标包内资源将无法解析；已改为依赖包先于目标包加载并补测试。

## 独立审查与行数回收（收尾轮）

编排方在集成完成后发起两项收尾工作：对 loading-runtime 做独立审查（该切片由编排自行实施、缺少独立审查），以及回收触顶的行数预算。

### 独立审查结论与处置

独立审查按只读合同执行（``mozi-code-review` + 编排下发的审查简报），给出 **P0=1、P1=3、P2=5、P3=6**，并明确指出「作者自审的 15/15 是在替身忽略包形参的前提下取得的」。这与编排自审「无未解决 P0-P2」的结论直接冲突，说明自审不足以替代独立审查。

| 严重度 | 发现 | 处置 |
|---|---|---|
| P0 | 资源加载把包实参写死为 ``null``，真实引擎直接判失败：非编辑器下所有资源加载不可用 | 已修：从包加载器取得包创建请求并传给引擎；补回归测试 |
| P1 | 延迟卸载从不释放本机包体（内存永不回收，与省内存目标相反） | 已修：新增 ``IAssetEngine.UnloadBundle``，卸载时真正释放并断言 |
| P1 | 提供者未按寻址键共享，同键重复调用引擎加载接口 | 已修：按复用键共享单一提供者 + 同键只加载一次的断言 |
| P1 | ``InstantiateAsync`` 从未进入调度器，await 与协程永不完成 | 已修：提交到全局调度器 + 异步实例化测试 |
| P2×5 | 优先级注册表从未登记、``ParseCount`` 被卸载归零、场景路径忽略清单、依赖边只增不减、销毁不取消在途加载 | 全部已修 |
| P3×6 | 其中「替身过宽掩盖 P0」「加载回调无销毁守卫」已修；其余（``ELoadKind.All`` 语义、VIP 预留文档矛盾、每帧分配、``Destroy`` 可见性等）记录为残余风险 | 部分修复 + 记录 |

根因值得单独记录：**宽松的测试替身让 P0 通过了绿灯**。因此本轮不仅修缺陷，还改了引擎接缝（资源加载接收包创建请求而非裸 ``AssetBundle``）并把替身改为严格（无包即失败），使同类缺陷不可能再被掩盖。该教训已按 ``mozi-reflect`` 记入 ``.mozi/knowledge/lessons/4-architecture-design.md``。

### 行数回收

回收前核心 7965 附近逼近 8000 上限；按「只删死代码与重复实现」的原则处理：

- 删除声明但无调用者的成员（``ResourcePackage.RegisterDependencies``、``BundleCache.LoadedCount/PendingUnloadCount``、``BundleLoader.Providers/RemoveDependent``、``LoadingSettings.MaxConcurrentLoads``、``ProviderBase.RefCount/Kind``、``DownloadTask.RetryAttempts``、``DownloadTaskRegistry.TryGet``、``SimulateManifestProvider.IsEditorSimulateMode`` 等）与重构后产生的死状态（``BundleLoader.Payload``）。
- 合并重复实现：``RemoteVersionOperation`` 与 ``UpdateManifestOperation`` 的请求状态机抽出 ``RemoteRequestOperation``；微信与抖音桥接抽出 ``MiniGamePlatformBridge``（原为逐字节相同的两份 265 行实现）。
- 合并 ``ResourcePackage`` 中并行的 ``m_Providers`` 列表与 ``m_ProvidersByKey`` 字典为单一事实来源。

顺带修掉一处测试缺陷：download 冒烟用「900 帧」作为上限，而它依赖回环 HTTP 往返；在与其他 PlayMode 用例同批运行时，快速帧会先于网络往返耗尽上限造成偶发失败。已改为按真实时间设上限。

### 新增机械门禁

平台桥接整体处于平台条件编译内，编辑器与 EditMode/PlayMode 都不编译它们，此前只有一次性人工编译矩阵。已新增 ``Tools/ci/check_platform_compile.sh``：用 Unity 自带 Mono 编译器按 10 种平台定义组合编译桥接文件集，当前 **10/10 通过（0 error）**。该脚本由编排新增，落在 build-toolchain 设计与 ``Tools/ci`` 边界内，未计入任何切片的 ``changed_files``。

### 收尾轮后的统一验证

全部 11 条设计声明命令再次逐字执行：**11/11 exit 0，无空跑**。关键结果：foundation 38/38、manifest 18/18、file-access 19/19、build-toolchain 27/27、loading EditMode 19/19 与 PlayMode 4/4、download EditMode 17/17 与 PlayMode 2/2、platforms 3 通过 6 跳过（真机待验收）。全量 EditMode 单次运行 147 项：141 通过、0 失败、6 跳过。

### 收尾复核发现的产物版本不同步（已修复）

收尾复核（本轮目录清理前的「待删脚本效果是否已落地」核对）发现：commit `5c6d816` 为记录收尾轮契约修复把 foundation、loading-runtime、download-system 三份设计升至 v3，但只改了设计文件，未同步对应计划的 `design_version` 与结果的 `plan_version`。后果是 `delivery_contracts.py ready` 与 `build-result` 对这三个切片均报 `DESIGN_VERSION_MISMATCH` / `PLAN_VERSION_MISMATCH`（7 份中 3 份不通过），本记录此前「7 份全部通过」的声明一度不再成立。

处置：

- 三份计划 frontmatter 的 `version` 与 `design_version` 升至 3（沿用本项目既有约定：计划升版只动 frontmatter，变更说明由设计承载）。
- 三份 BuildResult 重新出具为 `plan_version: 3`，并补记 v3 契约变更对应的审查条目：foundation `R-6`（`ReleaseRequester` 幂等化）、loading-runtime `IR-P2f`/`IR-P3c`/`IR-P3d`/`IR-P3e`、download-system `R-11`/`R-12`；同时把 download `R-7`（零填充合成内容）按 v3 的实际行为改为已解决。
- 三份结果的 verification 证据刷新为修复后的收尾轮统一验证数字；`loop.cycles_used` 按实际轮次校正（foundation 3/3、loading-runtime 5/5、download-system 2/3）。
- 复核后：`ready` 7/7 通过，`build-result` 7/7 通过。

不足：该不同步由人工复核发现，不是机械门禁在流程中拦截。`ready` 与 `build-result` 都能测出它，但此前没有任何一步在做完「设计升版」后强制重跑这两个门禁；设计升版缺少「同轮重跑 ready 与 build-result」的机械约束。

## 统一验证

见 `.mozi/work/artifacts/nextasset/unified-verification.json`：逐字执行全部设计声明的验证命令（去重集合，共 11 条），记录每条命令的退出码与 Unity 结果 XML 的 total/passed/failed/skipped。存在非零退出码或匹配 0 个测试时不得报告成功。

## 待验收与残余风险

- 待验收（人工，不得视为通过）：platform-adapters 的 AC-1、AC-2、AC-3、AC-4、AC-5、AC-9（微信与抖音真机、WebGL 浏览器）。`delivery_contracts.py` 要求 acceptance 全部为 passed、无法表达「待验收」，故这 6 条在 BuildResult 中以 evidence 前缀「【待验收，未验证】」与附加字段 `verification_state: pending-manual` 标注；整体 status 不代表这 6 条已验收。
- 行数预算（收尾轮后实测）：核心 7198 / 7200、平台适配 570 / 800、总计 7768 / 8000、编辑器 1922 / 3000，门禁 exit 0。设计期分项目标普遍被超过（download 实测约 1900 / 目标 700 为最严重），设计目标不是验收条件，但核心仅余 2 行，任何增量都需先回收。
- 各切片 BuildResult 的 residual_risks 记录本切片内残余风险（如真实 BuildPipeline.BuildAssetBundles 路径未被 EditMode 测试覆盖、WebGL 内存缓存无上限、平台定义符号名需真机核对、Android 压缩 StreamingAssets 无法用 System.IO 读取等）。

### 提交前复核（构建后外部提交使预算门禁转红）

本记录与各 BuildResult 是**构建当时**的取证。提交前复核发现 `HEAD` 已在其后前进了多个提交，其中两个改了运行时核心代码：

| commit | 变更 | 核心行数 |
|---|---|---|
| `85795c9` | `feat(collector): support short addresses without collisions`（`Runtime/Manifest/AddressRules.cs` +28） | +28 |
| `cce7384` | `feat(loading): resolve custom addresses in editor simulation`（`Runtime/Loading/AssetEngine.cs` +17） | +17 |

结果：`python3 Tools/ci/check_line_budget.py` 现在输出 `runtime core: 7243 / 7200` 并 **exit 1**；总计入 7813 / 8000；编辑器因同期新增工具窗口达 4879，其上限已在 `a81ae09` 由 3000 上调至 6000。

这不是本次编排引入的，但它改变了「核心仅余 2 行」这条结论的现值：**收尾轮回收出的余量已被后续两个功能提交吃掉并转为超限**。本记录保留收尾轮实测（7198 / 7200）作为当时事实，不据此后的数值回改；后续要么继续回收行数，要么上调核心预算，需单独决策。

## 与 mozi-build 合同的偏差

- BuildResult 落盘路径与格式（已消解）：合同原写 `.yaml` 且「YAML 结构与模板一致」，但唯一校验入口 `delivery_contracts.py build-result` 只接受 JSON，二者矛盾。本编排当时以机器校验器为准使用严格 JSON，并已把技能文本修正为 `<plan>-build-result.json`；现合同、落盘路径（`.mozi/work/artifacts/<feature_id>/build-results/`）与本编排一致，不再构成偏差。此处保留记录以便追溯。
