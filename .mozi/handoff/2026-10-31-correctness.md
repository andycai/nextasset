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

工作树含用户既有改动，不能满足 parallel playbook 的干净主树条件：实现串行，不在共享目录并发写；独立角色只读或在冻结候选复验。第一片先将 #1 句柄重入与 pending Release 固化为失败测试，然后最小修复、同命令转绿、逐片提交。不得把审计探针的输出当作新候选已验证。

## 未纳入的既有改动

`Assets/Samples/teris3d/Art/Materials/Ghost.mat`、`Assets/Settings/URP-*.asset`、`Packages/packages-lock.json`、`ProjectSettings/ProjectSettings.asset` 为既有修改；`.mozi/artifacts/`、`.mozi/tmp/`、`Assets/NextAssetBuildSettings.asset*`、`Packages/com.unity.pipeline/`、`docs/mozi/agent-notes/implemented/process/2026-10-22-pipeline-package-backported-to-2022-lts.md` 为既有未跟踪内容。不得清理、回退或纳入本轮提交。

## 缺口

Unity 2022.3.60f1 位于 `/Applications/Unity/Unity.app/Contents/MacOS/Unity`。测试使用 `-runTests -testPlatform EditMode|PlayMode -testResults <xml>`，不加 `-quit`，必须解析 XML total/passed。运行期间不编辑源码。宏编译不替代小游戏 SDK、IL2CPP 或设备验收；本轮未承诺设备测试。

结论：审计已完成且授权范围明确，六项实现尚未开始。
证据等级：实测
证据：基线 `git rev-parse HEAD`；`git status --short` 与既有脏改动一致；无运行中的 Unity 测试进程。
剩余不确定性：修复后的 Unity 行为、独立验收与审查均待执行。
