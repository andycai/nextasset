#!/usr/bin/env bash
# 在构建出来的播放器里量「按路径加载」与「按字节加载」的差价（编辑器测不出来的部分）。
#
#   bash scripts/run-player-bench.sh [夹具版本目录] [包体文件] [迭代次数]
#
# 默认夹具：.worktrees/perf-and-slim/Bundles/Bench/SpaceShooter/1.0.0（基准脚本产出，格式 5），
# 默认包体：该目录下最大的文件。播放器只构建一次，第二次起直接复用 Builds/PlayerBench/PlayerBench.app。
# 产出：.mozi/artifacts/player-bench/<时间戳>/{result.json,player.log,build.log}，并在终端打印 JSON。
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
UNITY="${UNITY:-/Applications/Unity/Unity.app/Contents/MacOS/Unity}"
FIXTURE="${1:-$ROOT/.worktrees/perf-and-slim/Bundles/Bench/SpaceShooter/1.0.0}"
BUNDLE="${2:-$(ls -S "$FIXTURE"/* 2>/dev/null | grep -vE '\.(bytes|hash|txt)$' | head -1)}"
ITERS="${3:-5}"
APP="$ROOT/Builds/PlayerBench/PlayerBench.app"
STAMP="$(date +%Y%m%d-%H%M%S)"
OUT="$ROOT/.mozi/artifacts/player-bench/$STAMP"
mkdir -p "$OUT"

echo "==> Unity: $UNITY"
echo "==> 夹具: $FIXTURE"
echo "==> 包体: $BUNDLE"

PLAYER_BIN="$APP/Contents/MacOS/$(ls "$APP/Contents/MacOS" 2>/dev/null | grep -v '\.dylib$' | head -1)"

if [ ! -x "${PLAYER_BIN:-/nonexistent}" ]; then
    echo "==> 构建播放器（首次约 2–4 分钟）"
    "$UNITY" -batchmode -nographics -projectPath "$ROOT" \
        -executeMethod NextAsset.PlayerBench.Editor.PlayerBenchBuilder.Build \
        -logFile "$OUT/build.log" || { echo "构建失败，见 $OUT/build.log"; exit 1; }
fi

"$PLAYER_BIN" -batchmode -nographics -logFile "$OUT/player.log" \
    -benchFile "$BUNDLE" -benchIters "$ITERS" -benchOut "$OUT/result.json" || true

if [ ! -f "$OUT/result.json" ]; then
    echo "播放器没有产出结果，见 $OUT/player.log"
    exit 1
fi

python3 - "$OUT/result.json" <<'PY'
import json, statistics, sys
data = json.load(open(sys.argv[1]))
rows = {}
for r in data['runs']:
    rows.setdefault(r['route'], []).append(r)
print(f"包体 {data['bundleBytes']} 字节，每路 {data['iterations']} 次（另各 1 次热身）")
for route, samples in rows.items():
    ms = [s['ms'] for s in samples]
    heap = [s['managedDeltaBytes'] for s in samples]
    print(f"  {route:6s} 中位 {statistics.median(ms):8.3f} ms   最小 {min(ms):8.3f}   峰值托管增量中位 {statistics.median(heap)/1024/1024:8.3f} MB")
PY
echo "==> 结果: $OUT/result.json"
