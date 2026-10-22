#!/usr/bin/env python3
"""生成 nextasset 各切片的隔离 worker 任务包（过程产物，不是产品文件）。"""
from __future__ import annotations

import importlib.util
import re
import sys
from pathlib import Path

REPO = Path("/Users/andy/Workspace/github/andycai/nextasset")
ART = REPO / ".mozi/work/artifacts/nextasset"
PKG = ART / "task-packages"
RESULTS = ART / "build-results"
WTROOT = REPO / ".worktrees"
VALIDATOR = ".agents/skills/mozi-plan/scripts/delivery_contracts.py"
BT = chr(96)
FENCE = BT * 3

SLICES = [
    "foundation",
    "manifest",
    "file-access",
    "build-toolchain",
    "loading-runtime",
    "download-system",
    "platform-adapters",
]

BRANCH = {
    "foundation": "na/s1-foundation",
    "manifest": "na/s2-manifest",
    "file-access": "na/s3-file-access",
    "build-toolchain": "na/s4-build-toolchain",
    "loading-runtime": "na/s5-loading-runtime",
    "download-system": "na/s6-download-system",
    "platform-adapters": "na/s7-platform-adapters",
}

COMMIT = {
    "foundation": "feat(foundation): implement async operation framework and utilities",
    "manifest": "feat(manifest): implement manifest format, addressing and version files",
    "file-access": "feat(file-access): implement unified file access layer",
    "build-toolchain": "feat(build): implement collector, bundle pipeline and simulate manifest",
    "loading-runtime": "feat(loading): implement package cache, handles and loading api",
    "download-system": "feat(download): implement download scheduler and update flow",
    "platform-adapters": "feat(platforms): implement wechat, douyin and webgl bridges",
}

DEPS = {
    "foundation": "无（地基切片）",
    "manifest": "nextasset-foundation 已集成",
    "file-access": "nextasset-foundation 已集成",
    "build-toolchain": "nextasset-foundation、nextasset-manifest 已集成",
    "loading-runtime": "nextasset-foundation、nextasset-manifest、nextasset-file-access、nextasset-build-toolchain 已集成",
    "download-system": "nextasset-foundation、nextasset-manifest、nextasset-file-access 已集成",
    "platform-adapters": "nextasset-file-access、nextasset-download-system 已集成",
}

UNITY_NOTES = [
    "- Unity 二进制：/Applications/Unity/Unity.app/Contents/MacOS/Unity。工作区首次运行会先做资源导入，耗时数分钟；不要因为慢而中止。",
    "- 用 -testFilter 时若匹配不到任何测试，Unity 可能仍返回退出码 0。每次运行后必须解析 Logs/*.xml，确认 total 与 passed 数量大于 0 并把数量写进证据；匹配 0 个测试一律按失败处理。",
    "- 测试失败时 Unity 返回非 0 退出码。命令失败必须保留失败输出，不得隐藏。",
    "- 不要并发启动两个 Unity batchmode 进程指向同一工作区。",
]


def load_validator():
    spec = importlib.util.spec_from_file_location("dc", REPO / VALIDATOR)
    mod = importlib.util.module_from_spec(spec)
    sys.modules["dc"] = mod
    spec.loader.exec_module(mod)
    return mod


def code(text):
    return BT + text + BT


def build(slug, base_commit):
    dc = load_validator()
    design = ART / ("2026-10-14-" + slug + "-design.md")
    plan = ART / ("2026-10-14-" + slug + "-plan.md")
    meta = dc.parse_frontmatter(design)
    allowed = meta["allowed_paths"]
    commands = meta["verification"]
    acs = sorted(set(re.findall(r"\bAC-\d+\b", design.read_text(encoding="utf-8"))),
                 key=lambda s: int(s.split("-")[1]))
    tasks = len(re.findall(r"^### T-\d+", plan.read_text(encoding="utf-8"), re.M))
    branch = BRANCH[slug]
    workdir = WTROOT / branch.replace("/", "-")
    result = RESULTS / ("nextasset-" + slug + "-build-result.json")

    out = []
    add = out.append
    add("# 任务包：nextasset-" + slug)
    add("")
    add("## 身份与位置")
    add("- plan: " + code("nextasset-" + slug) + "（plan_version = " + str(meta["version"]) + "）")
    add("- base_commit: " + code(base_commit))
    add("- 依赖前提：" + DEPS[slug])
    add("- 工作区（隔离 worktree，只在其中改动）: " + code(str(workdir)))
    add("- 分支: " + code(branch))
    add("- 计划: " + code(".mozi/work/artifacts/nextasset/2026-10-14-" + slug + "-plan.md")
        + "（" + str(tasks) + " 个任务单元，按序执行）")
    add("- 设计: " + code(".mozi/work/artifacts/nextasset/2026-10-14-" + slug + "-design.md"))
    add("- FRD: " + code(".mozi/work/artifacts/nextasset/2026-10-14-" + slug + "-frd.md"))
    add("")
    add("以上三个文档路径相对于工作区根。开始前先完整读完设计、计划与 FRD，并读 .mozi/AGENTS.md。")
    add("")
    add("## 执行边界（allowed_paths，来自设计文档，唯一权威）")
    add(FENCE)
    out.extend(allowed)
    add(FENCE)
    add("禁止改动上述之外的产品文件。允许的例外：Logs/（测试产物）以及本文档末尾要求写出的 BuildResult 文件。"
        "不得修改 .mozi/work/artifacts/ 下的 FRD、设计、计划文档。")
    add("")
    add("## 验证命令（来自设计文档；写进 BuildResult 的 command 字段时必须逐字一致，含前后反引号）")
    for i, c in enumerate(commands, 1):
        add(str(i) + ". " + c)
    add("")
    add("实际执行时去掉外层反引号。")
    add("")
    add("## Unity 注意事项")
    out.extend(UNITY_NOTES)
    add("")
    add("## TDD 要求（mode = required）")
    add("本切片新增用户可观察行为，必须先写会失败的测试。保留红灯证据（失败测试名与失败输出摘要）与实现后的绿灯证据"
        "（同一测试通过），两者都写进 BuildResult 的 tdd.red 与 tdd.green。")
    add("")
    add("## 闭环纪律")
    add("按计划顺序推进；每个周期：实施一个可观察切片 → 跑针对性命令 → 再跑上面全部验证 → 只读审查本次全部改动"
        "（正确性、可读性、架构、安全、性能、验收覆盖、路径边界）→ 修复 P0–P2 后回到验证。周期上限 3，"
        "审查发现 P3 只记录不新开周期。")
    add("实施报告是未经验证的声明：审查按代码与证据本身判定。审查只读，不改工作树。")
    add("若设计或计划自相矛盾，或任务无法在 allowed_paths 内完成，停止并把 status 记为 blocked，写明 blocker，"
        "不要擅自偏离设计。")
    add("")
    add("## 提交范围（重要）")
    add("- 只提交落在 allowed_paths 内的文件（源码、asmdef、脚本、测试）。")
    add("- 不要提交 Unity 生成的 .meta 文件。文件与目录的 .meta 由编排阶段统一生成并提交；worker 提交它们会在集成时产生 GUID 冲突。")
    add("- 不要使用 git add -A 或 git add .；逐个列出要提交的路径。")
    add("- 提交后自查 git show --stat --name-only HEAD：只应出现 allowed_paths 内的路径。")
    add("")
    add("## 结果要求")
    add("1. 把本切片全部改动提交为一个技术 commit（工作区内，分支 " + code(branch) + "）："
        + code(COMMIT[slug]) + "。不要提交 Logs/、Library/、Temp/、.vscode/。")
    add("2. 把 BuildResult 写成严格 JSON（不是 YAML 语法），文件路径：")
    add("   " + code(str(result)))
    add("   写到主工作区这个绝对路径（不要写进你的 worktree，也不要提交它）。")
    add("3. 回复中给出：commit sha、changed_files 概览、BuildResult 的绝对路径与 status。")
    add("")
    add("### BuildResult JSON 结构（字段名与闭集取值必须一致）")
    add(FENCE + "json")
    add("{")
    add('  "plan": "nextasset-' + slug + '",')
    add('  "plan_version": ' + str(meta["version"]) + ',')
    add('  "status": "passed",')
    add('  "changed_files": ["' + allowed[0] + '/Example.cs"],')
    add('  "acceptance": [{"id": "' + acs[0] + '", "status": "passed", "evidence": "..."}],')
    add('  "verification": [{"command": "<上面第 1 条命令逐字复制>", "exit_code": 0, "evidence": "..."}],')
    add('  "review": [{"id": "R-1", "severity": "P3", "file": "<path>:12", "summary": "...", "resolved": true}],')
    add('  "residual_risks": [],')
    add('  "tdd": {"mode": "required", "red": ["..."], "green": ["..."]},')
    add('  "loop": {"cycles_used": 1, "max_cycles": 3},')
    add('  "deviations": [],')
    add('  "blocker": null')
    add("}")
    add(FENCE)
    add("约束（机器校验，逐条核对）：")
    add("- status 取值只能是 passed、failed、blocked；plan_version 必须等于 " + str(meta["version"]) + "。")
    add("- changed_files 每一项都必须落在上面的 allowed_paths 之内（相对工作区根的 POSIX 路径）。")
    add("- verification 必须包含上面全部命令，command 字符串逐字一致（含反引号），exit_code 全部为 0。")
    add("- acceptance 必须覆盖设计文档中出现的每一个 AC-* 编号，本切片为 " + "、".join(acs) + "，每项 status 为 passed。")
    add("- tdd.mode = required 且 tdd.red、tdd.green 均非空。")
    add("- review 中不存在 resolved 为 false 的 P0、P1、P2 条目。")
    add("- loop.max_cycles 取值 1..5 且 loop.cycles_used 不大于 loop.max_cycles。")
    add("")
    add("## 自查命令（提交前在工作区执行）")
    add(FENCE + "bash")
    add("python3 " + VALIDATOR + " build-result .mozi/work/artifacts/nextasset/2026-10-14-" + slug
        + "-design.md " + str(result))
    add(FENCE)
    add('必须输出 {"ok": true, "issues": []}。')

    PKG.mkdir(parents=True, exist_ok=True)
    target = PKG / ("nextasset-" + slug + ".md")
    target.write_text("\n".join(out) + "\n", encoding="utf-8")
    return target


if __name__ == "__main__":
    print(build(sys.argv[1], sys.argv[2]))
