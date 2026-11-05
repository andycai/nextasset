#!/usr/bin/env python3
"""csproj 同步门禁：确认磁盘上的每个 .cs 都已进入 Unity 生成的 csproj。

存在理由（2026-10-29 教训，本会话再次反复踩到）：
Unity 的 *.csproj 是生成物，新加的 .cs 在 Unity 下一次重新生成之前不在其中。
此期间 `dotnet build` 会因为"根本没编译这个文件"而报 0 error（假绿），
而 LSP 会对着这些文件报满屏 CS0246 —— 于是真实编译错误和幽灵报错混在一起，
每次都要重新判断一遍。这条命令把这件事变成一条可复跑的判定。

用法：
    python3 Tools/ci/check_csproj_sync.py [工程根目录]

判定：
    0  磁盘与 csproj 一致，可以相信 dotnet build 的结论
    1  有不一致：先跑一次 Unity 批处理重新生成 csproj，再复验
    2  找不到 csproj（多半是 Unity 从没打开过这个工程）

注意：它只证明"文件进了工程"，不证明代码正确。代码正确仍以
`dotnet build` 的 error 数与 Unity 日志里的 `error CS` 为准。
"""

from __future__ import annotations

import pathlib
import sys

# 每个程序集目录 -> 承载它的 csproj。只列本项目自己的程序集：
# Unity 内置包与 Library/PackageCache 不归我们管。
ASSEMBLIES = {
    "Assets/NextAsset/Runtime": "NextAsset.Runtime.csproj",
    "Assets/NextAsset/Editor": "NextAsset.Editor.csproj",
    "Assets/NextAsset/Tests": "NextAsset.Tests.csproj",  # 占位，下面按 asmdef 细分
    "Assets/Samples": "Samples.csproj",  # 占位，可能不存在
}


def csproj_files(root: pathlib.Path) -> dict[str, set[str]]:
    """读全部根目录 csproj，返回 {csproj 名: {相对路径...}}。"""
    result: dict[str, set[str]] = {}
    for path in sorted(root.glob("*.csproj")):
        try:
            text = path.read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue
        files = set()
        for line in text.splitlines():
            stripped = line.strip()
            if not stripped.startswith('<Compile Include="'):
                continue
            start = stripped.index('"') + 1
            end = stripped.index('"', start)
            files.add(stripped[start:end].replace("\\", "/"))
        result[path.name] = files
    return result


def main() -> int:
    root = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else ".").resolve()
    projects = csproj_files(root)
    if not projects:
        print(f"FAIL: {root} 下没有 csproj；先用 Unity 打开一次工程", file=sys.stderr)
        return 2

    # 所有 csproj 的并集：一个文件只要被任何一个工程收录就算"已登记"，
    # 因为程序集划分由 asmdef 决定，本脚本不重复判断归属。
    registered: set[str] = set()
    for files in projects.values():
        registered |= files

    missing: list[str] = []
    for path in root.glob("Assets/**/*.cs"):
        rel = path.relative_to(root).as_posix()
        if rel not in registered:
            missing.append(rel)

    if not missing:
        print(f"OK: {len(registered)} 个已登记文件覆盖 Assets/ 下全部 .cs")
        return 0

    print(f"FAIL: {len(missing)} 个 .cs 不在任何 csproj 里（dotnet build 会漏编译它们）:", file=sys.stderr)
    for rel in sorted(missing):
        print(f"  {rel}", file=sys.stderr)
    print("\n修法：用 -batchmode -quit 跑一次 Unity，让它重新生成 csproj，然后复验。", file=sys.stderr)
    return 1


if __name__ == "__main__":
    sys.exit(main())
