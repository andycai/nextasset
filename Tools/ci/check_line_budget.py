#!/usr/bin/env python3
"""运行时代码与编辑器代码行数门禁。

运行时目录超出上限以非零状态结束；编辑器目录超出上限仅打印告警并以零状态结束。
上限值以脚本常量集中定义，命令行参数仅用于验证门禁本身（临时调低上限）。
"""

from __future__ import annotations

import argparse
import pathlib
import sys

RUNTIME_TOTAL_LIMIT = 8000
RUNTIME_CORE_LIMIT = 7200
RUNTIME_PLATFORM_LIMIT = 800
EDITOR_LIMIT = 3000

RUNTIME_DIR = pathlib.Path("Assets/NextAsset/Runtime")
RUNTIME_PLATFORM_DIR = RUNTIME_DIR / "Platform"
EDITOR_DIR = pathlib.Path("Assets/NextAsset/Editor")


def count_lines(directory: pathlib.Path) -> int:
    """统计目录下全部 .cs 文件的物理行数；目录不存在时返回 0。"""
    if not directory.is_dir():
        return 0
    return sum(
        len(path.read_text(encoding="utf-8").splitlines())
        for path in sorted(directory.rglob("*.cs"))
    )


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
    args = parser.parse_args(argv)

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
