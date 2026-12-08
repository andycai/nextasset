#!/usr/bin/env bash
# 性能基线：跑 TickBenchmarkTests，把每台机器的数字归档到 .mozi/artifacts/bench/<时间戳>/。
#
# 测的是框架自身的每帧托管开销（测试替身引擎，不碰真实 IO/解压），
# 因此优化前后必须用同一台机器、同一份脚本对比，跨机器的数字不可比。
#
# 用法：scripts/run-bench.sh [额外的 Unity 参数...]
# 环境：UNITY 覆盖编辑器路径；OUT_DIR 覆盖归档目录。
# 退出码：0 = 全部用例通过；1 = 有用例失败或跑不起来。

set -uo pipefail

UNITY="${UNITY:-/Applications/Unity/Unity.app/Contents/MacOS/Unity}"
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
STAMP="$(date +%Y%m%d-%H%M%S)"
OUT_DIR="${OUT_DIR:-$ROOT/.mozi/artifacts/bench/$STAMP}"

mkdir -p "$OUT_DIR"

{
  echo "date: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
  echo "host: $(hostname)"
  echo "os: $(uname -srm)"
  echo "cpu: $(sysctl -n machdep.cpu.brand_string 2>/dev/null || echo unknown)"
  echo "mem: $(sysctl -n hw.memsize 2>/dev/null || echo unknown)"
  echo "unity: $UNITY"
  echo "head: $(git -C "$ROOT" rev-parse --short HEAD) $(git -C "$ROOT" log -1 --pretty=%s)"
} > "$OUT_DIR/machine.txt"

echo "==> 归档目录: $OUT_DIR"

NEXTASSET_BENCH_OUT="$OUT_DIR/tick.json" \
"$UNITY" -batchmode -nographics -projectPath "$ROOT" \
  -runTests -testPlatform EditMode \
  -testFilter NextAsset.Loading.Tests.TickBenchmarkTests \
  -testResults "$OUT_DIR/bench.xml" -logFile "$OUT_DIR/unity.log" "$@" > /dev/null 2>&1
unity_exit=$?

if [ -f "$OUT_DIR/tick.json" ]; then
  echo "==> 数字:"
  cat "$OUT_DIR/tick.json"
else
  echo "FAIL 没有产出 tick.json；日志尾部："
  tail -n 40 "$OUT_DIR/unity.log"
  exit 1
fi

python3 - "$OUT_DIR/bench.xml" <<'PY'
import sys
import xml.etree.ElementTree as ET

try:
    root = ET.parse(sys.argv[1]).getroot()
except Exception as exception:  # noqa: BLE001 - 结果文件缺失/损坏都要显式报错
    print("FAIL 无法读取结果文件: %s" % exception)
    sys.exit(1)

total = int(root.get('total', 0))
failed = int(root.get('failed', 0))
passed = int(root.get('passed', 0))
print("==> total=%d passed=%d failed=%d" % (total, passed, failed))
for case in root.iter('test-case'):
    if case.get('result') == 'Failed':
        for failure in case.iter('failure'):
            print("FAIL %s\n     %s" % (case.get('name'), (failure.findtext('message') or '').strip()[:400]))
if failed or total != passed:
    sys.exit(1)
PY
status=$?

if [ $status -ne 0 ]; then
  echo "==> 日志：$OUT_DIR/unity.log"
  exit 1
fi

if [ "${unity_exit}" -ne 0 ]; then
  echo "WARN 编辑器退出码 ${unity_exit}（结果已解析完，按上面结论判定）"
fi
