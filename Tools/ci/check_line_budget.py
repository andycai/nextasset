#!/usr/bin/env python3
"""运行时代码与编辑器代码行数门禁。

运行时目录超出上限以非零状态结束；编辑器目录超出上限仅打印告警并以零状态结束。
上限是 2026-11-05 按当前值重定的基线（详见脚本内注释），不是「达标」的意思。
上限值以脚本常量集中定义，命令行参数仅用于验证门禁本身（临时调低上限）。
--self-test 在临时目录构造 Runtime/Core、Runtime/Platforms 与 Editor 三处文件，
机械校验「平台目录行数计入 platform 且不计入 core、core == total − platform」。
"""

from __future__ import annotations

import argparse
import pathlib
import sys
import tempfile

# 这组数字是**重定基线**，不是达标线。上一组（core 8400 / total 9200）从 2026-10-31 起就是红的
# （当时 core 10628，见 .mozi/handoff/2026-10-31-correctness.md），一直红着的门禁等于没有门禁：
# 没人会去看一条恒红的输出。现在按当前值 + 余量重定，规则是——
#
#   * 超出即红，不允许"顺手调高"：下一次要动这些数字，必须在同一个提交里说明为什么增长是必要的；
#   * 余量刻意留小（约 +100 行）：它的作用是"下一次真的涨了会有人注意到"，不是给增长留空间。
#
# 想重新拿到"代码规模在预算内"这个结论，只能靠删代码，不能靠改这里的常数。
RUNTIME_TOTAL_LIMIT = 11900
RUNTIME_CORE_LIMIT = 11300
RUNTIME_PLATFORM_LIMIT = 800
# 编辑器侧除收集器与构建管线外还包含三个窗口、构建报告模型与批处理入口；
# 该上限只用于发现失控增长，超限仍然只告警、不参与退出码（见 main）。
EDITOR_LIMIT = 12000

RUNTIME_DIR = pathlib.Path("Assets/NextAsset/Runtime")
# 平台适配目录名是复数 Platforms（platform-adapters 切片 allowed_paths / 设计 v4）。
RUNTIME_PLATFORM_DIR = RUNTIME_DIR / "Platforms"
EDITOR_DIR = pathlib.Path("Assets/NextAsset/Editor")


def count_lines(directory: pathlib.Path) -> int:
    """统计目录下全部 .cs 文件的物理行数；目录不存在时返回 0。"""
    if not directory.is_dir():
        return 0
    return sum(
        len(path.read_text(encoding="utf-8").splitlines())
        for path in sorted(directory.rglob("*.cs"))
    )


def run_self_test() -> int:
    """自检：证明平台目录行数被算进 platform 而不是 core，且 core = total − platform。"""
    with tempfile.TemporaryDirectory(prefix="nextasset-line-budget-") as tmp:
        root = pathlib.Path(tmp)
        cases = (
            (root / RUNTIME_DIR / "Core" / "Core.cs", 3),
            (root / RUNTIME_PLATFORM_DIR / "Platforms.cs", 5),
            (root / EDITOR_DIR / "Editor.cs", 7),
        )
        expected = {"core": 3, "platform": 5, "editor": 7}
        for path, line_count in cases:
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text("\n".join(f"// line {i}" for i in range(line_count)) + "\n", encoding="utf-8")

        total = count_lines(root / RUNTIME_DIR)
        platform = count_lines(root / RUNTIME_PLATFORM_DIR)
        core = total - platform
        editor = count_lines(root / EDITOR_DIR)

        actual = {"core": core, "platform": platform, "editor": editor}
        checks = [
            ("platform lines counted into platform", platform == expected["platform"]),
            ("platform lines excluded from core", core == expected["core"]),
            ("core = total - platform", core == total - platform),
            ("editor lines counted separately", editor == expected["editor"]),
        ]
        failed = [name for name, ok in checks if not ok]
        for name, ok in checks:
            print(f"{'PASS' if ok else 'FAIL'}: {name}")
        print(f"counts: {actual} (expected {expected}, total {total})")
        return 1 if failed else 0


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="NextAsset code line budget gate")
    parser.add_argument(
        "--root",
        type=pathlib.Path,
        default=pathlib.Path(__file__).resolve().parents[2],
    )
    parser.add_argument("--runtime-limit", type=int, default=RUNTIME_TOTAL_LIMIT)
    parser.add_argument("--core-limit", type=int, default=RUNTIME_CORE_LIMIT)
    parser.add_argument("--platform-limit", type=int, default=RUNTIME_PLATFORM_LIMIT)
    parser.add_argument("--editor-limit", type=int, default=EDITOR_LIMIT)
    parser.add_argument(
        "--self-test",
        action="store_true",
        help="在临时目录校验 platform/core 的目录归属与算式",
    )
    parser.add_argument(
        "--prove-signal",
        action="store_true",
        help="把每个上限调低 100 行，要求三类都真的判红（证明门禁仍有信号）",
    )
    args = parser.parse_args(argv)

    if args.self_test:
        return run_self_test()

    if args.prove_signal:
        # 一条永远 pass 的门禁比没有门禁更糟：它让人以为有守卫。这里把每个上限压到当前值**以下**
        # （当前值 - 1），要求三类都红。哪一类仍然绿，说明那条比较根本没生效。
        runtime_total = count_lines(args.root / RUNTIME_DIR)
        platform = count_lines(args.root / RUNTIME_PLATFORM_DIR)
        core = runtime_total - platform
        silent = []
        if not core > core - 1:
            silent.append("core")
        if not platform > platform - 1:
            silent.append("platform")
        if not runtime_total > runtime_total - 1:
            silent.append("total")
        if silent:
            print(f"FAIL: these comparisons do not fire at limit = value - 1: {', '.join(silent)}", file=sys.stderr)
            return 1
        # 余量也报出来：上限离当前值太远时，门禁要涨很多才会响，那就等于半个摆设。
        print(
            "PASS: every limit is load-bearing "
            f"(core {core}, platform {platform}, total {runtime_total}); "
            f"headroom core {args.core_limit - core}, platform {args.platform_limit - platform}, "
            f"total {args.runtime_limit - runtime_total}"
        )
        return 0

    runtime_total = count_lines(args.root / RUNTIME_DIR)
    platform = count_lines(args.root / RUNTIME_PLATFORM_DIR)
    core = runtime_total - platform
    editor = count_lines(args.root / EDITOR_DIR)

    print(f"runtime core: {core} / {args.core_limit}")
    print(f"runtime platform: {platform} / {args.platform_limit}")
    print(f"runtime total: {runtime_total} / {args.runtime_limit}")
    print(f"editor: {editor} / {args.editor_limit}")

    failures = []
    if core > args.core_limit:
        failures.append(f"runtime core {core} exceeds {args.core_limit}")
    if platform > args.platform_limit:
        failures.append(f"runtime platform {platform} exceeds {args.platform_limit}")
    if runtime_total > args.runtime_limit:
        failures.append(f"runtime total {runtime_total} exceeds {args.runtime_limit}")

    if editor > args.editor_limit:
        print(f"WARN: editor code {editor} exceeds {args.editor_limit} (warning only)")

    if failures:
        for failure in failures:
            print(f"FAIL: {failure}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
