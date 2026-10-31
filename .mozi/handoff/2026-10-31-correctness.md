# 正确性收口交接

基线 6552871b472c346b2674003ecb0e3e0305382ce6
复验命令 `python3 Tools/ci/check_line_budget.py --self-test`

## 目标与授权

用户于 2026-10-31 批准实施审计候选 #1、#2、#5、#6、#8、#9，并同步补 #17 中对应的失败回归测试。目标是轻量、易懂、可扩展的 Unity 资源库，不兼容 YooAsset，不承担历史包袱。未批准 #3/#4/#7/#10–16/#18–23，不顺带实施。

完成判据：六项原始缺陷先红后绿，Unity EditMode/相关 PlayMode 测试真实执行且无失败；平台宏编译不退化；full 档 A 自测、B 非作者独立验收、C 另一非作者审查均对冻结候选进行，P0/P1 无未处置项。未跑的验证不能记 PASS。

## 当前证据

审计基线为上述 SHA；此前未修改代码。源码审计及临时实源探针发现：完成回调释放首句柄会漏通知第二个句柄；释放未完成句柄仍为 Running；Destroy 不 Abandon 挂起 payload；平台桥接同名文件跨包覆盖；重复 raw 清单让 TryRead 抛异常；构建目录黑名单允许 docs，版本允许路径穿越。临时探针在 `/tmp/nextasset-audit.3yYJxR`，不是 Unity 引擎验收。

此前实测：`python3 Tools/ci/check_line_budget.py` 报 core 10628/8400、runtime 11230/9200 超限；`--self-test` 四项通过；`Tools/ci/check_platform_compile.sh` 十个宏组合通过（非完整 SDK/IL2CPP）。未跑 Unity 测试、小游戏设备或性能对标。

## 切片与接口边界

- #1：完成通知抗回调重入；释放 pending 句柄进入失败终态并唤醒等待者；异常隔离，不破坏后续通知。
- #2：Destroy 标记生命周期先于回调；取消/清空本包调度，幂等 Abandon payload；不得影响其他包，无法取消的引擎请求需收尾。
- #5：平台 writable 按包隔离 read/write/list/delete，不改变本地 sandbox 语义。
- #6：TryRead 拒绝无效清单并返回 error/null；清单事实不可变，索引与条目一致。
- #8：自动/手动驱动只由一个所有者决定，两队列可保留；场景切换、域重载禁用需验证。
- #9：写入/删除只落受管根，包名/版本必须安全单段；拒绝穿越/符号链接边界，测试仅操作临时目录。
- #17：上述每项补先红后绿测试，保留已有测试。

## 执行方式与下一步

工作树含用户既有改动，不能满足 parallel playbook 的干净主树条件：实现串行，不在共享目录并发写；独立角色只读或在冻结候选复验。已按切片实现并本地提交；最后代码候选为 `fd668cb695a966f26e6ecc73aa5bcb4b8df1f7f6`。不得把审计探针的输出当作新候选已验证。

## 未纳入的既有改动

`Assets/Samples/teris3d/Art/Materials/Ghost.mat`、`Assets/Settings/URP-*.asset`、`Packages/packages-lock.json`、`ProjectSettings/ProjectSettings.asset` 为既有修改；`.mozi/artifacts/`、`.mozi/tmp/`、`Assets/NextAssetBuildSettings.asset*`、`Packages/com.unity.pipeline/`、`docs/mozi/agent-notes/implemented/process/2026-10-22-pipeline-package-backported-to-2022-lts.md` 为既有未跟踪内容。不得清理、回退或纳入本轮提交。

## 缺口

Unity 2022.3.60f1 位于 `/Applications/Unity/Unity.app/Contents/MacOS/Unity`。测试使用 `-runTests -testPlatform EditMode|PlayMode -testResults <xml>`，不加 `-quit`，必须解析 XML total/passed。运行期间不编辑源码。宏编译不替代小游戏 SDK、IL2CPP 或设备验收；本轮未承诺设备测试。

## 接手恢复点（2026-11-01）

实现提交：`1c2d175` #1、`e8b8456` #2、`db96296` #5、`2fa74e9` #6、`0bc6313` #8、`e8378df` #9、`67c73d6` 第一轮独立发现项、`fd668cb` 第二轮元数据名碰撞及场景卸载幂等。

实测：最终代码候选全量 EditMode `295 total / 289 passed / 0 failed / 6 skipped`（`/tmp/nextasset-full-edit.xml`）。平台编译脚本十个宏组合通过（`/tmp/nextasset-final-platform.log`）。先红后绿涵盖 pending Release、完成回调重入、销毁挂起供给、平台跨包同名文件、非法清单、驱动接管、非托管目录与元数据碰撞。临时 XML 不入库，重跑使用项目 ARCHITECTURE 中的 Unity 命令。

B 第一轮发现未清理场景请求、底层写入口绕过与清单header/直接重复项；均已补修。C 第一轮发现同键重载误删新 provider，已补修并先红后绿。B 第二轮发现元数据文件名碰撞，已补修。C 第二轮确认原 P1 已修复，明确其仅源码审查，不是原生场景验证。

最终 B：在 `fd668cb` 独立编译真实清单源码，确认元数据文件名碰撞在直接构造及字节读取两条路径均被拒绝；独立全量 PlayMode `22 total / 22 passed / 0 failed / 0 skipped`（`/tmp/nextasset-B-final-play.xml`），父级已解析 XML 核对。最终 C：在同一候选完整审查 `67c73d6..fd668cb` 四文件增量，未发现新增 P0/P1；这是源码推断，不是引擎实测。两轮自动修复额度已用尽，不继续扩大实现范围。

行数门禁仍失败：core `10702/8400`、runtime `11304/9200`；原基线分别 `10628`、`11230`，本轮净增 74。平台 `602/800`、editor `6714/12000` 未超限。没有调高阈值，不把正确性修复当作轻量化指标完成。

缺口：真实场景停在 0.9 时 Destroy、禁用域重载的运行态迁移未覆盖，现有 PlayMode 全绿不能代表这两项。无设备/IL2CPP/小游戏 SDK 验证。文件系统检查不防恶意并发节点替换。独立性为角色声明级。知识层相对链接与 Agent Note 四章节检查通过；`docs/mozi/manifest.json` 不存在，声明双向检查无法执行；LESSONS 未改，格式与7条容量检查通过，活跃 Agent Notes 为9条，不触发归档。

补充边界：显式 `Unload()` 后再 `Release/Destroy` 的幂等性只经源码审查，未有专门卸载次数回归；自定义永不完成请求的 drain 无超时，UWR 配置为30秒；直接构造器与反序列化器并非所有结构校验完全相同。最终 C 为增量复审，不代表全仓无缺陷。改进判定为有条件达标：授权正确性实现及现有回归已收口，轻量化行数目标未达标，未验证边界仍需后续实测。

结论：授权范围已实现，但上述引擎边界与行数门禁仍有明确缺口。
证据等级：实测
证据：上述提交、测试 XML 与可复跑命令；原有用户脏改动未纳入。
剩余不确定性：见恢复点中的验证缺口；不可将本文当作小游戏平台上线批准。
