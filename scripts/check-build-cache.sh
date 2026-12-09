#!/usr/bin/env bash
# 验证「构建快是因为 SBP 的内容缓存」——以及这份缓存可以备份/还原。
#
#   scripts/check-build-cache.sh [管线]
#
# 三步：建一次填充缓存 → 把 Library/BuildCache 挪走再建（慢）→ 还原再建（快）。
# 有缓存那次必须明显快于无缓存那次，否则说明「缓存命中」的假设不成立，脚本以非零退出。
# 备份留在 .mozi/artifacts/build-cache-backup/，不写进工程受管目录。
set -euo pipefail

cd "$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)"
PIPELINE="${1:-ScriptableBundle}"
BACKUP=".mozi/artifacts/build-cache-backup"
CACHE="Library/BuildCache"
UNITY="${UNITY:-/Applications/Unity/Unity.app/Contents/MacOS/Unity}"

pack_time() {
  grep -oE "阶段 打包 [0-9.]+s" "$1" | tail -1 | grep -oE "[0-9.]+"
}

run_build() {
  "$UNITY" -batchmode -nographics -quit -projectPath "$PWD" \
    -executeMethod NextAsset.Editor.Build.BuildCommand.BuildFromSettings \
    -nextAssetOutput "Bundles/BuildBaseline" -nextAssetPackage all \
    -nextAssetPipeline "$PIPELINE" -logFile "$1" >/dev/null 2>&1 || true
}

STAMP="$(date +%Y%m%d-%H%M%S)"
DIR=".mozi/artifacts/check-build-cache/$STAMP"
mkdir -p "$DIR"

echo "== 1/3 建一次，填充缓存"
run_build "$DIR/warm-seed.log"

echo "== 2/3 挪走 ${CACHE}，再建（应当明显变慢）"
rm -rf "$BACKUP"
cp -R "$CACHE" "$BACKUP"
rm -rf "$CACHE"
run_build "$DIR/no-cache.log"
NO_CACHE="$(pack_time "$DIR/no-cache.log")"

echo "== 3/3 还原备份，再建（应当回到快）"
rm -rf "$CACHE"
cp -R "$BACKUP" "$CACHE"
run_build "$DIR/with-cache.log"
WITH_CACHE="$(pack_time "$DIR/with-cache.log")"

echo "无缓存 打包 ${NO_CACHE:-?}s / 有缓存 打包 ${WITH_CACHE:-?}s"

awk -v no="$NO_CACHE" -v with="$WITH_CACHE" 'BEGIN {
  if (no == "" || with == "") { print "结论：没读到打包耗时，看日志"; exit 1 }
  if (no <= with * 1.2) { print "结论：缓存没有带来预期加速，假设不成立"; exit 1 }
  printf "结论：缓存有效，且可从备份还原（%.1fx）\n", no / with
}'
