import importlib.util, re, sys, pathlib
ROOT = pathlib.Path("/Users/andy/Workspace/github/andycai/nextasset")
spec = importlib.util.spec_from_file_location("dc", ROOT / ".agents/skills/mozi-plan/scripts/delivery_contracts.py")
m = importlib.util.module_from_spec(spec); sys.modules["dc"] = m; spec.loader.exec_module(m)
ART = ROOT / ".mozi/work/artifacts/nextasset"
ok = True
for slug in ("foundation","manifest","file-access","build-toolchain","loading-runtime","download-system","platform-adapters"):
    d = ART / ("2026-10-14-" + slug + "-design.md")
    p = ART / ("2026-10-14-" + slug + "-plan.md")
    want = set(m._ids(d.read_text(encoding="utf-8"), "AC-"))
    got = set(m._ids(p.read_text(encoding="utf-8"), "AC-"))
    missing = sorted(want - got, key=lambda s: int(s.split("-")[1]))
    extra = sorted(got - want)
    flag = "OK " if not missing and not extra else "BAD"
    if missing or extra:
        ok = False
    print(flag, slug, "AC_design=", len(want), "AC_plan=", len(got), "missing=", missing, "extra=", extra)
print("ALL_OK" if ok else "HAS_PROBLEM")
