import re, pathlib, collections, json

ROOT = pathlib.Path("/Users/andy/Workspace/github/andycai/nextasset")
RT = ROOT / "Assets/NextAsset/Runtime"

files = sorted(RT.rglob("*.cs"))
all_text = {}
for p in sorted((ROOT / "Assets").rglob("*.cs")):
    all_text[p] = p.read_text(encoding="utf-8", errors="replace")
joined = "\n".join(all_text.values())

# name occurrence counts across all of Assets
counts = collections.Counter(re.findall(r"\b([A-Za-z_]\w{2,})\b", joined))

decl = re.compile(
    r"^\s*(?:public|internal|protected|private)\s+(?:static\s+|readonly\s+|const\s+|virtual\s+|override\s+|sealed\s+|abstract\s+|async\s+|new\s+)*"
    r"(?:[\w<>,\[\]\.\?]+\s+)?([A-Za-z_]\w{2,})\s*(?:\(|=>|\{|=|;)",
    re.M)

candidates = []
for p in files:
    text = all_text[p]
    for m in decl.finditer(text):
        name = m.group(1)
        if name in ("set", "get", "return", "using", "namespace", "class", "struct", "interface", "enum", "void", "if", "for", "while", "switch", "case", "break", "else", "new", "var", "this", "base"):
            continue
        if counts[name] <= 1:
            line = text[:m.start()].count("\n") + 1
            candidates.append((str(p.relative_to(ROOT)), line, name, text.splitlines()[line-1].strip()[:100]))

print("declaration-only candidates:", len(candidates))
for c in candidates:
    print("  %s:%d  %s  |  %s" % c)

# line composition per module
print()
print("=== composition (total / code / comment / blank) ===")
def classify(p):
    total = code = comment = blank = 0
    in_block = False
    for line in all_text[p].splitlines():
        total += 1
        s = line.strip()
        if not s:
            blank += 1
            if in_block:
                pass
            continue
        if in_block:
            comment += 1
            if "*/" in s:
                in_block = False
            continue
        if s.startswith("//"):
            comment += 1
        elif s.startswith("/*"):
            comment += 1
            if "*/" not in s:
                in_block = True
        else:
            code += 1
    return total, code, comment, blank

mods = ["AsyncOperation","Utility","Manifest","FileAccess","Loading","Package","Download","Platforms","EditorBridge"]
for mod in mods:
    t = c = cm = b = 0
    for p in files:
        if p.relative_to(RT).parts[0] == mod:
            a, bb, cc, dd = classify(p)
            t += a; c += bb; cm += cc; b += dd
    print("%-14s total=%5d code=%5d comment=%5d blank=%5d" % (mod, t, c, cm, b))
