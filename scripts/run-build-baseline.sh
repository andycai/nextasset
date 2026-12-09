#!/usr/bin/env bash
# 构建侧基线：同一份收集配置连续构建两次，打印各阶段与 SBP 逐任务耗时。
# 用途是给「构建慢在哪」提供数字；不做任何优化，只跑构建并落日志。
#
#   scripts/run-build-baseline.sh [次数] [包名] [管线]
#
# 管线默认 ScriptableBundle：它是工程的默认管线，也是耗时的大头；
# 工程内的 Assets/NextAssetBuildSettings.asset 目前写的是 AssetBundle（未跟踪的本地文件），
# 所以不显式传 -nextAssetPipeline 时量到的是另一条管线的数字。
#
# 输出：.mozi/artifacts/build-baseline/<时间戳>/build-N.log，以及控制台汇总的
#       阶段行（[NextAsset] 阶段 ...）与 SBP 任务行（[NextAsset] SBP 任务 ...）。
set -euo pipefail

cd "$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)"
UNITY="${UNITY:-/Applications/Unity/Unity.app/Contents/MacOS/Unity}"
RUNS="${1:-2}"
PACKAGE="${2:-all}"
PIPELINE="${3:-ScriptableBundle}"
OUT="Bundles/BuildBaseline"
STAMP="$(date +%Y%m%d-%H%M%S)"
DIR=".mozi/artifacts/build-baseline/$STAMP"
mkdir -p "$DIR"

for i in $(seq 1 "$RUNS"); do
  log="$DIR/build-$i.log"
  start=$(date +%s)
  "$UNITY" -batchmode -nographics -quit -projectPath "$PWD" \
    -executeMethod NextAsset.Editor.Build.BuildCommand.BuildFromSettings \
    -nextAssetOutput "$OUT" -nextAssetPackage "$PACKAGE" \
    -nextAssetPipeline "$PIPELINE" \
    -logFile "$log" >/dev/null 2>&1 || true
  end=$(date +%s)
  echo "== 第 $i 次（墙钟 $((end - start))s）$log"
  grep -E "\[NextAsset\] (阶段|SBP 步骤)" "$log" | sed 's/^.*\[NextAsset\]/[NextAsset]/'
  echo "error CS: $(grep -c 'error CS' "$log")"
done
