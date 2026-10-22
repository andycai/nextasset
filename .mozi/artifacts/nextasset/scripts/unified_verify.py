#!/usr/bin/env python3
"""统一验证：逐字执行全部设计声明的验证命令，并把结果记录为 JSON。

命令取自各设计 frontmatter 的 verification 字段（去重），由本脚本负责：
- 逐字执行（去掉外层反引号），保留个人退出码；
- Unity 命令执行后解析 -testResults 指向的 XML，取 total/passed/failed/skipped；
- 输出一份完整记录到指定路径，供编排记录引用。
"""
from __future__ import annotations

import json
import pathlib
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

ROOT = pathlib.Path("/Users/andy/Workspace/github/andycai/nextasset")
ART = ROOT / ".mozi/work/artifacts/nextasset"
BT = chr(96)
SLUGS = ["foundation", "manifest", "file-access", "build-toolchain",
         "loading-runtime", "download-system", "platform-adapters"]


def load_validator():
    import importlib.util
    spec = importlib.util.spec_from_file_location(
        "dc", ROOT / ".agents/skills/mozi-plan/scripts/delivery_contracts.py")
    mod = importlib.util.module_from_spec(spec)
    sys.modules["dc"] = mod
    spec.loader.exec_module(mod)
    return mod


def collect_commands():
    dc = load_validator()
    commands = []
    for slug in SLUGS:
        meta = dc.parse_frontmatter(ART / ("2026-10-14-" + slug + "-design.md"))
        for raw_cmd in meta.get("verification", []):
            cmd = raw_cmd.strip()
            if cmd.startswith(BT) and cmd.endswith(BT):
                cmd = cmd[1:-1]
            if cmd not in commands:
                commands.append(cmd)
    return commands


def parse_xml(cmd: str):
    m = re.search(r'-testResults\s+"?([^"\s]+)"?', cmd)
    if not m:
        return None
    path = pathlib.Path(m.group(1).replace("$PWD", str(ROOT)))
    if not path.exists():
        return {"xml": str(path), "missing": True}
    root = ET.parse(path).getroot()
    return {
        "xml": str(path),
        "total": int(root.get("total") or 0),
        "passed": int(root.get("passed") or 0),
        "failed": int(root.get("failed") or 0),
        "skipped": int(root.get("skipped") or 0),
        "result": root.get("result"),
    }


def main():
    commands = collect_commands()
    records = []
    for i, cmd in enumerate(commands, 1):
        print("[%d/%d] %s" % (i, len(commands), cmd[:110]), flush=True)
        proc = subprocess.run(cmd, shell=True, cwd=str(ROOT),
                              capture_output=True, text=True)
        entry = {"command": BT + cmd + BT, "exit_code": proc.returncode}
        xml = parse_xml(cmd)
        if xml is not None:
            entry["tests"] = xml
        if proc.returncode != 0:
            entry["stderr_tail"] = proc.stderr[-2000:]
        records.append(entry)
        print("    exit=%s tests=%s" % (proc.returncode, xml), flush=True)

    out = {"commands": records,
           "all_zero": all(r["exit_code"] == 0 for r in records),
           "no_empty_match": all(
               ("tests" not in r) or (r["tests"].get("total", 0) > 0)
               for r in records)}
    target = ART / "unified-verification.json"
    target.write_text(json.dumps(out, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print("all_zero=%s no_empty_match=%s -> %s" % (out["all_zero"], out["no_empty_match"], target))
    return 0 if (out["all_zero"] and out["no_empty_match"]) else 1


if __name__ == "__main__":
    raise SystemExit(main())