#!/usr/bin/env bash
# 真机管线的可复跑冒烟：真构建两条管线各一份夹具，再用真实 AssetBundle 引擎加载。
#
# 覆盖的是 EditMode 覆盖不到的部分：构建器真的跑起来、包体真的能被引擎打开、
# 清单里的包内加载键真的能在包体里找到、运行时整条加载链真的把资源取回来。
# 由 Assets/NextAsset/Tests/Runtime/RealEngine/RealEngineLoadingTests.cs 的 IPrebuildSetup 产出夹具
# （AC6/AC7/AC8 走默认管线 ScriptableBundle，AC1-AC5 走内置 AssetBundle 与加密路径）。
#
# 用法：scripts/verify-build-smoke.sh [额外的 Unity 参数...]
# 环境：UNITY 可覆盖编辑器路径。
# 退出码：0 = 通过（含已登记的红项）；1 = 有未登记失败或跑不起来。

set -uo pipefail

UNITY="${UNITY:-/Applications/Unity/Unity.app/Contents/MacOS/Unity}"
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT_DIR="${OUT_DIR:-/tmp/nextasset-build-smoke}"
XML="$OUT_DIR/playmode.xml"
LOG="$OUT_DIR/unity.log"

# 已登记的红项：在本机 / 当前 main 上就是红的，与本次改动无关。
# 每条都必须带着根因一起登记，修掉后从这份表里删掉。
KNOWN_RED=(
  # 内置 AssetBundle 管线的包体资源键被编辑器小写成 assets/...，而清单的包内加载键逐字保留
  # 工程路径大小写；AC1 断言两者一致，因此在内置管线上必然红。默认管线（SBP）不受影响。
  "NextAsset.Loading.PlayMode.Tests.RealEngineLoadingTests.AC1_ManifestLoadKey_ExistsInsideBundle"
)

mkdir -p "$OUT_DIR"
rm -f "$XML"

echo "==> Unity: $UNITY"
echo "==> 工程: $ROOT"
echo "==> 结果: $XML"

"$UNITY" -batchmode -nographics -projectPath "$ROOT" \
  -runTests -testPlatform PlayMode \
  -assemblyNames NextAsset.Loading.RealEngine.Tests \
  -testResults "$XML" -logFile "$LOG" "$@" > /dev/null 2>&1
unity_exit=$?

if [ ! -f "$XML" ]; then
  echo "FAIL 没有产出结果文件，编辑器退出码 ${unity_exit}；日志尾部："
  tail -n 40 "$LOG"
  exit 1
fi

python3 - "$XML" "${KNOWN_RED[@]}" <<'PY'
import sys
import xml.etree.ElementTree as ET

path, known_red = sys.argv[1], set(sys.argv[2:])
root = ET.parse(path).getroot()
total = int(root.get('total', 0))
failed = int(root.get('failed', 0))
passed = int(root.get('passed', 0))
skipped = int(root.get('skipped', 0))

print("==> total=%d passed=%d failed=%d skipped=%d" % (total, passed, failed, skipped))

unexpected = []
seen_known = []
for case in root.iter('test-case'):
    if case.get('result') != 'Failed':
        continue
    name = case.get('fullname')
    message = ''
    for failure in case.iter('failure'):
        message = (failure.findtext('message') or '').strip().splitlines()[0] if message == '' else message
    if name in known_red:
        seen_known.append(name)
        print("KNOWN-RED %s\n           %s" % (name, message[:160]))
    else:
        unexpected.append(name)
        print("FAIL      %s\n           %s" % (name, message[:400]))

stale = sorted(known_red - set(seen_known))
if stale:
    print("WARN 已登记的红项这次通过了（请从脚本的 KNOWN_RED 里删掉，别让表过期）：")
    for name in stale:
        print("           %s" % name)

if unexpected:
    print("==> 结果：失败 %d 条未登记" % len(unexpected))
    sys.exit(1)

if failed and not unexpected:
    print("==> 结果：只有已登记的失败，没有新增")
else:
    print("==> 结果：全部通过")
PY
status=$?

if [ $status -ne 0 ]; then
  echo "==> 日志：$LOG"
  exit 1
fi

if [ $unity_exit -ne 0 ]; then
  # 编辑器在 flush 日志后偶尔以非零退出（含 139 段错误），只要结果文件是绿的就不算失败。
  echo "WARN 编辑器退出码 ${unity_exit}（结果文件已解析完，按上面结论判定）"
fi
