# 代理初始化

执行任何操作前，按以下顺序加载项目知识：

1. [`.mozi/knowledge/README.md`](.mozi/knowledge/README.md)
2. [`.mozi/knowledge/SOUL.md`](.mozi/knowledge/SOUL.md)
3. [`.mozi/knowledge/USER.md`](.mozi/knowledge/USER.md)
4. [`.mozi/knowledge/rules/GENERAL.md`](.mozi/knowledge/rules/GENERAL.md)
5. [`.mozi/knowledge/rules/ARCHITECTURE.md`](.mozi/knowledge/rules/ARCHITECTURE.md)
6. [`.mozi/knowledge/MEMORY.md`](.mozi/knowledge/MEMORY.md)
7. [`.mozi/knowledge/LESSONS.md`](.mozi/knowledge/LESSONS.md) 及 `.mozi/knowledge/lessons/` 下全部活跃分类文件

Agent Note 深层记录、handoff、artifact 和 LLM Wiki 等其他知识按任务需要读取，不进入默认启动上下文。

## 工作产物面

`.mozi/work/` 是工作产物面：只写与留存实现证据，不是稳定规则、模块事实或 Agent Note 的权威副本，也不进默认检索。产物树 `artifacts/`、`html/` 各由一份 `.ignore` 排除在 `rg`／`fd` 检索之外（需要历史产物时显式用 `rg -u` 或具体路径读取），`handoffs/` 与 `loops/` 保持可检索。

需要事实时读代码、测试与 `.mozi/knowledge/`；恢复会话只读最新一份 `handoffs/` 文档。产物写入路径与形态由各技能合同声明，本文件不复述。

## 状态面

`.mozi/state/` 是机器写入的状态面：账本、基线、缓存与生成索引按机制分目录存放（`.mozi/state/<机制>/<文件>`），它不是知识、不是证据，也不作为事实权威；人写知识仍只进 `.mozi/knowledge/`。该面由一份 `.ignore` 排除在 `rg`／`fd` 检索之外（需要时用 `rg -u` 或具体路径读取），因此它不进默认检索，也不该被当作可读来源。

## 行为约定

发现正在使用的技能内容过时（引用的路径、命令或合同已与当前仓库不符）时，当轮直接使用 `mozi-write-a-skill` 修正该技能，不等用户指令；修正后按该技能的审查流程确认。

## 模块知识

改动代码模块前，先列举目标模块目录确认是否含 `CONTEXT.md`（一次目录列举即可，不必检索全库），存在就先读它；只读目标模块的文件，不做全库扫描。改动后若产生源码无法推导的模块局部知识，按 `module-context-authoring-rule` 的门槛用 `mozi-context` 写入；无可写知识时不创建文件。

<!-- canonical-rule: module-context-authoring-rule -->
代码模块目录下的 `CONTEXT.md` 只承载源码与测试无法推导的模块局部知识。仅当「目标是含源码与/或测试的代码模块」且「知识模块局部、可复用、源码无法推导」时创建或更新它；不写入可从代码、测试或知识路由得到的格式、数值与事实，不写入一次性变更背景，不写入会随时间漂移的计数与耗时——需要数字时给出取数命令，不写结果。引用与符号名必须写在反引号内：时效校验只核对反引号片段，非反引号写下的引用不受机械保护，由人工复审承担；校验由 `mozi-context` 技能内的校验脚本执行，它随技能发布、不依赖任何仓库级设施。技能目录与不含源码及测试的目录一律拒绝；退役不做读取计数，以 `mozi-context` 的只读复审命令 `--review`（分级 `fresh`／`module-changed`／`stale-refs`／`missing`／`unknown`）作候选依据，其中 `missing` 列出有测试却还没有模块知识文件的目录（该建而未建），复审结论写入机器状态面的 `module-context` 复审账本（机制子目录形态见本文档「状态面」段），长期未复审且所属模块已多次变更的模块知识文件应并入教训体系并移除，不无限期保留。
<!-- /canonical-rule -->

## 自我纠错

遇到用户纠正、命令失败、实现缺陷、中途发现错误或可复用的更优做法时，立即使用 `mozi-reflect` 完成过滤、重复诊断、知识路由和当前任务修正。

纠错统一从 `mozi-reflect` 进入；`mozi-context` 只维护代码模块的主动知识，不接受技能目录目标。

## 会话收尾检查

每个会话结束前执行以下自查；这是兜底安全网，不改变「教训定型当下立即处理」的主路径：

1. 本会话是否有已发生但未记录的纠错、失败或更优做法？如有，立即用 `mozi-reflect` 补记。
2. 任务是否新增了流程或工具，或暴露了可复用的反复坑点（同一坑点第 2 次出现即触发）？如有，给出技能化推荐候选（附理由），经用户确认后用 `mozi-write-a-skill` 落地，不自动创建。
3. 本次变更属于「必须创建 Agent Note」的那一类吗？如是，是否已在同一变更中新增或更新记录？（门槛与豁免的判定见本文档末「Agent Notes」段，此处不复述。）
4. Agent Note 树是否产生明确归档候选？如有，记入复审入口（Agent Note 的只读候选报告）并说明候选分级，不自动处置；归档仍须经唯一入口技能的预览与显式应用。
5. 本次写过 lessons 或记忆热文件时，重跑 `validate_lessons.py` 确认预算未超限。
6. 本会话改动过含 `CONTEXT.md` 的代码模块，或产生了源码无法推导的模块局部知识吗？跑 `mozi-context --review`：`stale-refs` 在本次变更内同步修复，`module-changed` 复审后写账本，`missing` 按 `module-context-authoring-rule` 判断是否创建。

若实践中发现本清单无法靠提示约定保证执行，按 LESSONS.md 的重复失效诊断路径升级为宿主机器约束，不静默容忍漏执行。

## Agent Notes

<!-- canonical-rule: agent-note-value-threshold -->
只有同时存在长期影响与真实取舍，或形成兼容、协议、安全、持久化、架构归属等长期约束时，才必须在同一变更中新增或更新 Agent Note；普通实现、测试增补、文档同步和无取舍的跨文件修改不因规模而强制创建。
<!-- /canonical-rule -->
边缘情况的两个判定问题以 [`.mozi/knowledge/agent-notes/README.md`](.mozi/knowledge/agent-notes/README.md) 为唯一权威；这是代理行为约定，不接入自动门禁。

Agent Note 的唯一生命周期入口是 `mozi-agent-notes`，[`.mozi/knowledge/agent-notes/README.md`](.mozi/knowledge/agent-notes/README.md) 是其格式与生命周期的唯一权威规范。
