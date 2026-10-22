import json, pathlib

ROOT = pathlib.Path("/Users/andy/Workspace/github/andycai/nextasset")
for f in sorted((ROOT / ".mozi/work/artifacts/nextasset/build-results").glob("*.json")):
    j = json.loads(f.read_text(encoding="utf-8"))
    pend = [a["id"] for a in j["acceptance"]
            if any(k in str(a.get("evidence", "")) for k in ("待验收", "跳过", "Ignore", "未验证", "pending"))]
    print(f.name)
    print("   status=%s plan_version=%s changed=%d acceptance=%d verification=%d" % (
        j["status"], j["plan_version"], len(j["changed_files"]), len(j["acceptance"]), len(j["verification"])))
    print("   ac_pending_or_skipped:", pend or "none")
    print("   verification exit codes:", [v["exit_code"] for v in j["verification"]])
    open_findings = [f2 for f2 in j["review"] if f2.get("severity") in ("P0","P1","P2") and not f2.get("resolved", False)]
    print("   open P0-P2:", open_findings or "none")
    print("   tdd:", j["tdd"]["mode"], "loop:", j["loop"])
