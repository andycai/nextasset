#!/usr/bin/env python3
"""发版门禁：package.json 的 version、CHANGELOG 的条目与 git tag 必须一致。

存在理由：仓库在 v0.3.0 之前没有任何 tag，版本号只活在 `Assets/NextAsset/package.json` 里，
于是「发版」这件事没有任何可判定的信号——改了版本号不打 tag、打了 tag 忘了改版本号、
改了版本号忘了写 CHANGELOG，三种都会静默通过。用户从 Git URL 装包时拿到的是 package.json
的 version，而从 Release/Tag 找包的人看到的是 tag，两者不一致就是一次无法解释的「版本漂移」。

用法：
    python3 Tools/ci/check_version_tag.py [工程根目录]
    python3 Tools/ci/check_version_tag.py --self-test

判定：
    0  三者一致（或尚未发版：version 高于所有历史 tag 且 CHANGELOG 已记录）
    1  不一致：输出每一条问题与修法
    2  环境问题：找不到 package.json / CHANGELOG.md，或 git 不可用

规则（逐条输出，全部满足才算通过）：
    * `Assets/NextAsset/package.json` 的 version 是 `X.Y.Z`；
    * `Assets/NextAsset/CHANGELOG.md` 里有 `## [X.Y.Z]` 条目；
    * 若 HEAD 上有 `v*` tag，必须恰好是 `vX.Y.Z`（发版提交即 tag 指向的提交）；
    * 若 HEAD 上没有 tag，version 不得**低于**从 HEAD 可达的任何 `v*` tag。
      发版后的普通提交允许 version 与最新 tag 相等（下一个版本号在下次发版时才升），
      回退则一定是改错了——`git tag` 会拦住重复打同名 tag，不需要本脚本再拦。
"""

from __future__ import annotations

import argparse
import json
import pathlib
import re
import subprocess
import sys
import tempfile

PACKAGE_JSON = pathlib.Path("Assets/NextAsset/package.json")
CHANGELOG = pathlib.Path("Assets/NextAsset/CHANGELOG.md")

VERSION_RE = re.compile(r"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$")
TAG_RE = re.compile(r"^v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$")


class GateError(Exception):
    """环境问题（不是内容违规），以退出码 2 结束。"""


def git(root: pathlib.Path, *args: str) -> str:
    result = subprocess.run(
        ["git", *args],
        cwd=root,
        capture_output=True,
        text=True,
    )
    if result.returncode != 0:
        raise GateError(f"git {' '.join(args)} 失败：{result.stderr.strip()}")
    return result.stdout


def parse_version(text: str) -> tuple[int, int, int] | None:
    match = VERSION_RE.fullmatch(text.strip())
    if match is None:
        return None
    return tuple(int(part) for part in match.groups())  # type: ignore[return-value]


def read_package_version(package_path: pathlib.Path) -> str:
    if not package_path.is_file():
        raise GateError(f"找不到 {package_path}")
    try:
        data = json.loads(package_path.read_text(encoding="utf-8"))
    except json.JSONDecodeError as error:
        raise GateError(f"{package_path} 不是合法 JSON：{error}") from error
    version = data.get("version")
    if not isinstance(version, str):
        raise GateError(f"{package_path} 缺少字符串字段 version")
    return version


def changelog_has_entry(changelog_path: pathlib.Path, version: str) -> bool:
    if not changelog_path.is_file():
        raise GateError(f"找不到 {changelog_path}")
    text = changelog_path.read_text(encoding="utf-8")
    return re.search(rf"^##\s*\[{re.escape(version)}\]", text, re.MULTILINE) is not None


def tag_versions(root: pathlib.Path) -> dict[str, tuple[tuple[int, int, int], str]]:
    """返回 {tag 名: (版本元组, 提交 SHA)}，忽略不合 vX.Y.Z 形态的 tag。"""
    tags: dict[str, tuple[tuple[int, int, int], str]] = {}
    for name in git(root, "tag", "--list", "v*").splitlines():
        name = name.strip()
        match = TAG_RE.fullmatch(name)
        if match is None:
            continue
        commit = git(root, "rev-list", "-n1", name).strip()
        tags[name] = (tuple(int(part) for part in match.groups()), commit)  # type: ignore[assignment]
    return tags


def check(root: pathlib.Path) -> list[str]:
    version = read_package_version(root / PACKAGE_JSON)
    problems: list[str] = []

    parsed = parse_version(version)
    if parsed is None:
        problems.append(
            f"{PACKAGE_JSON} 的 version「{version}」不是 X.Y.Z（下一步：改成合法 semver 版本号）"
        )
        return problems

    if not changelog_has_entry(root / CHANGELOG, version):
        problems.append(
            f"{CHANGELOG} 缺少 `## [{version}]` 条目"
            "（下一步：在文件顶部按版本补一节，写清新增/修复/不兼容变更）"
        )

    tags = tag_versions(root)
    head = git(root, "rev-parse", "HEAD").strip()
    expected_tag = f"v{version}"

    head_tags = sorted(name for name, (_, commit) in tags.items() if commit == head)
    if head_tags:
        if head_tags != [expected_tag]:
            problems.append(
                f"HEAD 上的 tag 是 {', '.join(head_tags)}，但 package.json 的 version 是 {version}，"
                f"应当恰好是 {expected_tag}（下一步：二者对齐后再打 tag）"
            )
        return problems

    reachable = set(git(root, "tag", "--list", "v*", "--merged", "HEAD").split())
    for name, (tag_version, _) in sorted(tags.items()):
        if name not in reachable:
            continue
        if tag_version > parsed:
            problems.append(
                f"version {version} 低于已发布的 {name}，版本号不能回退"
                "（下一步：把 version 调回不小于最新 tag 的号；真发版时再升）"
            )
            break

    return problems


def _write(path: pathlib.Path, text: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")


def _git(root: pathlib.Path, *args: str) -> None:
    subprocess.run(["git", *args], cwd=root, check=True, capture_output=True, text=True)


def self_test() -> int:
    """在临时 git 仓库里跑五种状态，确认门禁会红/会绿。"""
    # (说明, package version, changelog 版本, tag 名, tag 打在上一提交, 期望 problem 数量)
    cases = [
        ("已发版且一致", "1.2.3", "1.2.3", "v1.2.3", False, 0),
        ("HEAD 有 tag 但版本号不等", "1.2.4", "1.2.4", "v1.2.3", False, 1),
        ("版本号回退到旧 tag 之下", "1.2.2", "1.2.2", "v1.2.3", True, 1),
        ("发版后继续开发，version 不动", "1.2.3", "1.2.3", "v1.2.3", True, 0),
        ("CHANGELOG 缺条目", "1.2.4", "1.2.3", None, False, 1),
    ]
    failures = 0
    for title, version, changelog_version, tag, tag_on_previous_commit, expected in cases:
        with tempfile.TemporaryDirectory() as raw:
            root = pathlib.Path(raw)
            _git(root, "init", "-q")
            _git(root, "config", "user.email", "self-test@example.com")
            _git(root, "config", "user.name", "self-test")
            _write(root / PACKAGE_JSON, json.dumps({"version": "1.2.3"}))
            _write(root / CHANGELOG, "# Changelog\n\n## [1.2.3] - 2026-01-01\n")
            _git(root, "add", "-A")
            _git(root, "commit", "-q", "-m", "base")
            if tag is not None and tag_on_previous_commit:
                _git(root, "tag", tag)
            _write(root / PACKAGE_JSON, json.dumps({"version": version}))
            _write(root / CHANGELOG, f"# Changelog\n\n## [{changelog_version}] - 2026-01-02\n")
            _git(root, "add", "-A")
            _git(root, "commit", "-q", "-m", "next")
            if tag is not None and not tag_on_previous_commit:
                _git(root, "tag", tag)
            problems = check(root)
            ok = len(problems) == expected
            print(f"{'PASS' if ok else 'FAIL'} {title}：期望 {expected} 条问题，实得 {len(problems)} 条")
            for problem in problems:
                print(f"     - {problem}")
            failures += 0 if ok else 1
    return 0 if failures == 0 else 1


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description="校验 package.json 版本、CHANGELOG 条目与 git tag 是否一致")
    parser.add_argument("root", nargs="?", default=".", help="工程根目录（默认当前目录）")
    parser.add_argument("--self-test", action="store_true", help="在临时仓库里验证门禁本身")
    args = parser.parse_args(argv)

    if args.self_test:
        return self_test()

    root = pathlib.Path(args.root).resolve()
    try:
        problems = check(root)
    except GateError as error:
        print(f"ERROR {error}", file=sys.stderr)
        return 2

    if not problems:
        print(f"OK version {read_package_version(root / PACKAGE_JSON)} 与 CHANGELOG、tag 一致")
        return 0

    for problem in problems:
        print(f"FAIL {problem}", file=sys.stderr)
    return 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
