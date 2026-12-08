#!/usr/bin/env bash
# 性能基线：把每台机器的数字归档到 .mozi/artifacts/bench/<时间戳>/，两段：
#   1) EditMode TickBenchmarkTests —— 框架自身的每帧托管开销（测试替身引擎，不碰真实 IO/解压）；
#   2) PlayMode RealBundleBenchTests —— 真实包体的首资源延迟、50 次加载中位延迟、
#      峰值托管内存增量、加载后空闲帧成本；夹具是 Space Shooter 的 ScriptableBundle 产物，
#      缺失时这里用 BuildCommand 产一次（约两分钟）；清单格式版本抬号后必须删掉
#      Bundles/Bench 让它重建，旧产物会被读取端按「不支持的清单格式版本」拒收。
# 优化前后必须用同一台机器、同一份脚本对比，跨机器的数字不可比。
#
# 用法：scripts/run-bench.sh [额外的 Unity 参数...]
# 环境：UNITY 覆盖编辑器路径；OUT_DIR 覆盖归档目录；SKIP_PLAYMODE=1 只跑 EditMode 段。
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

parse_results() {
python3 - "$1" <<'PY'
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
}

parse_results "$OUT_DIR/bench.xml"
status=$?

if [ $status -ne 0 ]; then
  echo "==> 日志：$OUT_DIR/unity.log"
  exit 1
fi

if [ "${unity_exit}" -ne 0 ]; then
  echo "WARN 编辑器退出码 ${unity_exit}（结果已解析完，按上面结论判定）"
fi

if [ "${SKIP_PLAYMODE:-0}" = "1" ]; then
  echo "==> 跳过 PlayMode 段（SKIP_PLAYMODE=1）"
  exit 0
fi

FIXTURE="$ROOT/Bundles/Bench/SpaceShooter"
if [ ! -d "$FIXTURE" ]; then
  echo "==> 构建真实包体夹具（Space Shooter / 默认管线），约两分钟"
  "$UNITY" -batchmode -nographics -projectPath "$ROOT" \
    -executeMethod NextAsset.Editor.Build.BuildCommand.BuildFromSettings \
    -nextAssetConfig "Assets/Samples/Space Shooter/GameSetting/SpaceShooterCollectorConfig.asset" \
    -nextAssetOutput Bundles/Bench/SpaceShooter -nextAssetNoCopy -nextAssetPackage all \
    -logFile "$OUT_DIR/fixture-build.log" > /dev/null 2>&1
  if [ ! -d "$FIXTURE" ]; then
    echo "FAIL 夹具构建失败；日志尾部："
    tail -n 30 "$OUT_DIR/fixture-build.log"
    exit 1
  fi
fi

echo "==> PlayMode 段：真实包体加载"
NEXTASSET_BENCH_OUT="$OUT_DIR/playmode.json" \
"$UNITY" -batchmode -projectPath "$ROOT" \
  -runTests -testPlatform PlayMode \
  -testFilter NextAsset.Loading.PlayMode.Tests.RealBundleBenchTests \
  -testResults "$OUT_DIR/bench-playmode.xml" -logFile "$OUT_DIR/unity-playmode.log" "$@" > /dev/null 2>&1
playmode_exit=$?

if [ -f "$OUT_DIR/playmode.json" ]; then
  echo "==> 真实包体数字:"
  cat "$OUT_DIR/playmode.json"
else
  echo "FAIL 没有产出 playmode.json；日志尾部："
  tail -n 40 "$OUT_DIR/unity-playmode.log"
  exit 1
fi

parse_results "$OUT_DIR/bench-playmode.xml" || {
  echo "==> 日志：$OUT_DIR/unity-playmode.log"
  exit 1
}

if [ "${playmode_exit}" -ne 0 ]; then
  echo "WARN PlayMode 编辑器退出码 ${playmode_exit}（结果已解析完，按上面结论判定）"
fi
