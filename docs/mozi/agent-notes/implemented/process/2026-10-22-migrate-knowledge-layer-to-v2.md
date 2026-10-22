# Agent Note: 知识层从 mozi v1 迁到 v2

Status: implemented

## 问题

本仓的代理知识层建立在 mozi v1 上：入口 `.mozi/AGENTS.md`，知识按 `.mozi/knowledge/`（`SOUL.md`、`USER.md`、`MEMORY.md`、`rules/`、`lessons/`、`agent-notes/`）分文件，技能是 21 个 `mozi-*` 链接。v2 换了一套合同：入口 `docs/mozi/AGENTS.md`，项目自有知识集中在 `docs/mozi/local/`（`USER.md`、`MEMORY.md`、`ARCHITECTURE.md`、`LESSONS.md`），Agent Note 有统一骨架与 `Status:` 行，形态由随知识层发布的 `docs/mozi/scripts/check.py` 判定，工作产物面是 `.mozi/artifacts/` 与 `.mozi/handoff/`。

两套合同不能共存：v1 的 `rules/`、`lessons/` 分类目录与 v2 的四文件模型重复；v1 的入口指向的路径在 v2 发布后不存在；继续叠加只会让代理按 v1 顺序加载到一半 v1、一半 v2。迁移不是换目录，是把每条旧知识重新路由到 v2 里唯一的权威去向。

## 决策

- **技能：** 删除 `.agents/`、`.claude/` 下 21 个指向 v1 checkout 的链接与两个 agent 定义，改用 v2 `unity` profile 的 9 个技能（`mozi-mode`、`unity-mode`、`unity-cli`、`unity-pipeline`、`ui-ugui` 与四个 office 技能），两个 harness 目录保持一致。
- **知识文件路由：** `SOUL.md` 的沟通人格进 `local/USER.md`「沟通人格」；旧 `USER.md` 四条偏好原样保留；旧 `MEMORY.md` 四条运行记忆原样保留，并补入两条 Unity 工具事实；`rules/ARCHITECTURE.md` 原本为空，重写为验证入口与稳定事实；`rules/GENERAL.md` 的 Karpathy 准则只保留「最小改动」「简单优先」两条进 `USER.md` 偏好，其余由 mozi-mode 的八条原则覆盖。
- **教训：** 旧 `lessons/` 十个条目不再原样搬运。`-runTests` 加 `-quit` 的空跑事实进 `MEMORY.md` 与 `ARCHITECTURE.md` 测试入口；FBX 导入器另存 `Materials/` 与 `LoadSceneAsync` 仅 play mode 两条进 `MEMORY.md`；宿主适配器按用户意图选择、大切片委派两条进 `USER.md`；帧驱动登记/释放幂等进 `ARCHITECTURE.md` 不变量；剩下四条（跨切片机械断言、宽松替身、死机制定级、移植前枚举 API）压缩成不超过 200 字的 `local/LESSONS.md` 条目，执行者标 `doc`。
- **Agent Note：** 六份记录已符合 v2 骨架，按原生命周期搬进 `docs/mozi/agent-notes/implemented/{architecture,process}/`，只修一处指向旧 artifact 目录的路径。旧 `agent-notes/README.md` 与各层 `AGENTS.md` 由 v2 托管内容替换。
- **工作产物：** `.mozi/work/artifacts/` 整棵树（含新增的 `2026-10-22-pipeline-backport/` 证据）搬到 `.mozi/artifacts/`，`.mozi/artifacts/.ignore` 保留检索排除语义；`.mozi/state/` 与 `.mozi/work/html/` 只有 `.ignore`、没有实际内容，删除。
- **模块文档：** 两个 `CONTEXT.md` 是本项目自有的模块局部事实，保留原文件与位置，只把指向旧知识层的链接改到 `docs/mozi/agent-notes/`；`local/ARCHITECTURE.md` 指向它们，作为「改动对应模块前先读」的入口。v2 不再发布模块上下文的编写与校验机制。

## 曾考虑的替代方案

**只换技能、保留 `.mozi/knowledge/` 结构。** 技能链接能升级，但 v2 的 `check.py` 只判 `docs/mozi/`，旧入口与旧分类目录永远不在任何检查的管辖内；而且两份 `USER.md`、两份 `MEMORY.md` 会并存，代理按入口加载到的版本取决于入口文件，冲突时没有裁决依据。落选原因：迁移的收益正是「一条知识只有一个权威去向」。

**把十个教训全部保留成条目。** v2 的格式与容量是机械合同：单条不超过 200 字、活跃条目不超过 15 条。旧条目平均三到五百字，全量搬运只能靠删信息硬压，或者放弃检查。落选原因：格式约束存在的前提是条目可被机器判，绕过它等于把 v1 的「靠自觉」搬进 v2。

**把两个 `CONTEXT.md` 折进 `ARCHITECTURE.md` 后删除。** 模块事实会在启动上下文里膨胀；删除 `Assets/` 下的文件与 `.meta` 还必须走 Unity Pipeline，而不只是为了整理文档去动工程资产。落选原因：保留原位置的成本只有一次链接修复，收益是模块内的读者仍能就近拿到术语与不变量。

**在 `.mozi/artifacts/` 内按 v2 简报命名重排历史产物。** 历史设计/FRD/计划是当时工作流的产物，重命名会让 Agent Note 与提交历史里的引用失去对象。落选原因：产物是证据，证据保留原貌；新工作才按 v2 命名。

## 后果

- 好处：入口、知识文件与决策记录都落到 v2 合同上，`docs/mozi/scripts/check.py` 能在本仓跑通，形态问题从此有失败信号；技能与 moziv2 checkout 同步，不再有 v1/v2 两套 playbook 并存。
- 好处：知识体积下降。十个长教训被路由到它们真正该在的位置（可执行事实进 `MEMORY`/`ARCHITECTURE`，行为偏好进 `USER`），启动上下文只留四条可复用的纠错规则。
- 代价：v1 `rules/GENERAL.md` 的多数条目只以「由 mozi-mode 原则覆盖」为依据被丢弃，没有再逐条对照；如果 mozi-mode 的原则未来改弱，这部分约束没有本仓副本。
- 代价：`CONTEXT.md` 失去自动校验与审查机制，只能靠「改动前先读」的人工纪律维持；条目的时效性由复审承担。
- 代价：教训条目压缩后丢失了具体复现细节，需要细节时只能回到 git 历史里的旧文件。
- 校验：`python3 docs/mozi/scripts/check.py` 通过；发布面 `status` 与只读诊断 `doctor` 均无违规（实测，2026-10-22）。
