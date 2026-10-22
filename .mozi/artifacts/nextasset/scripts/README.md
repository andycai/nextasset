# nextasset 编排脚手架（过程产物）

本目录留存 NextAsset 七切片多计划 Build 期间编排自用的工具。

背景：`mozi-build` 合同只规定任务包「必须携带什么」（设计路径、计划路径、`base_commit`、允许/禁止路径、验证命令、结果要求），未规定任务包与编排脚本的**格式、位置、命名与留存期**。因此 `task-packages/` 与 `scripts/` 这两级布局、任务包用 Markdown 承载、以及本目录的留存范围，都是本次编排自定的，不是合同要求。

## 保留的脚本

| 脚本 | 用途 |
|---|---|
| `generate.py` | 读三份文档 frontmatter，生成 7 份任务包到 `../task-packages/` |
| `unified_verify.py` | 逐字执行全部设计声明的验证命令（去重集合），产出 `../unified-verification.json`；解析 Unity 结果 XML 取 total/passed/failed/skipped |
| `ac_check.py` | 核对设计声明的 `AC-*` 是否全部出现在 BuildResult 的 `acceptance` 中 |
| `budget_analyze.py` | 按模块统计 `Runtime` 行数构成，支撑行数预算结论 |
| `audit_results.py` | 审计全部 BuildResult 的字段完整性与「待验收」标注 |

`generate.py` 会**覆盖** `../task-packages/` 下的文件；这些文件是派遣时的快照（见下），重新生成会改写派遣记录，非有需要不要运行。

## 未保留的内容

另有 22 个一次性改写与核查脚本在 2026-10-15 的目录清理中删除：其改动均已落地并体现在设计版本号与 commit 中，故不随产物入库。

```text
annotate_s7.py       dead2.py             deadcode.py          dump.py
fix_asyncop.py       fix_gen.py           fix_review_1.py      fix_s1_result.py
fix_s5_compile.py    fix_s5_tests.py      fix_s5_tests2.py     make_s5_result.py
reflect.py           revise_crosshash.py  revise_gate_v4.py    revise_manifest_v3.py
revise_s7_v3.py      revise_v2.py         show_ev.py           sumcheck.py
update_results.py    xmlcheck.py          __pycache__/
```

其中 `fix_asyncop.py`、`fix_s5_compile.py`、`fix_s5_tests.py`、`fix_s5_tests2.py` 已指向被删除的 `.worktrees/na-s5-loading-runtime`，属确定性失效脚本。

## 任务包版本说明

`../task-packages/*.md` 的 `plan_version` 记录**下发时**的计划版本（多数为 2）。三份计划（foundation、loading-runtime、download-system）在收尾轮后随设计升至 v3，任务包不回填——避免改写「当时下发了什么」这一派遣记录。
