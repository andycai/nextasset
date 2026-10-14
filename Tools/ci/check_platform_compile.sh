#!/usr/bin/env bash
# 平台桥接编译门禁：平台桥接整体处于平台条件编译内，编辑器与 EditMode/PlayMode 测试都不编译它们。
# 本脚本用 Unity 自带的 Mono 编译器按各平台定义组合编译桥接文件集，作为这些文件的机械验证。
# 用法：Tools/ci/check_platform_compile.sh [工程根目录]
set -u

ROOT="${1:-$(cd "$(dirname "$0")/../.." && pwd)}"
UNITY="${UNITY_ROOT:-/Applications/Unity/Unity.app/Contents}"
MCS="$UNITY/MonoBleedingEdge/bin/mcs"
API="$UNITY/MonoBleedingEdge/lib/mono/4.7.1-api"
REFDIR="$UNITY/Managed/UnityEngine"
OUT="$(mktemp -d)"

if [ ! -x "$MCS" ]; then
  echo "FAIL: 未找到 mcs: $MCS" >&2
  exit 1
fi

REFS=(-r:"$API/mscorlib.dll" -r:"$API/System.dll" -r:"$API/System.Core.dll" -r:"$API/Facades/netstandard.dll")
for name in UnityEngine.CoreModule UnityEngine.UnityWebRequestModule UnityEngine.UnityWebRequestAssetBundleModule; do
  [ -f "$REFDIR/$name.dll" ] && REFS+=(-r:"$REFDIR/$name.dll")
done

SOURCES=()
while IFS= read -r f; do SOURCES+=("$f"); done < <(
  # 桥接只依赖这两个契约文件，不需要来源实现与编辑器专用文件。
  printf '%s\n' "$ROOT/Assets/NextAsset/Runtime/FileAccess/IFileAccess.cs"
  printf '%s\n' "$ROOT/Assets/NextAsset/Runtime/FileAccess/IPlatformBridge.cs"
  find "$ROOT/Assets/NextAsset/Runtime/Platforms" -name '*.cs'
  find "$ROOT/Assets/NextAsset/Runtime/Utility" -name '*.cs'
)

COMMON_DEFINES="NEXTASSET_PLATFORM_COMPILE_CHECK"

run_case() {
  local label="$1"; shift
  local defines="$1"; shift
  # 至少一个元素：bash 3.2 在 set -u 下不接受空数组展开
  local define_args=("-define:__NEXTASSET_CASE__")
  for d in $defines; do define_args+=("-define:$d"); done
  local log="$OUT/$label.log"
  if "$MCS" -target:library -nologo -langversion:latest -nostdlib -nowarn:0169,0649,0414,1685 \
      "${define_args[@]}" -define:"$COMMON_DEFINES" \
      "${REFS[@]}" -out:"$OUT/$label.dll" "${SOURCES[@]}" >"$log" 2>&1; then
    printf 'PASS  %-24s %s\n' "$label" "$defines"
    return 0
  else
    printf 'FAIL  %-24s %s\n' "$label" "$defines"
    grep -E 'error CS' "$log" | sort -u | head -15 | sed 's/^/      /'
    return 1
  fi
}

fails=0
run_case none            ""                                                          || fails=$((fails+1))
run_case wechat          "UNITY_WECHAT_MINI_GAME"                                     || fails=$((fails+1))
run_case wechat-alias    "WEIXINMINIGAME"                                             || fails=$((fails+1))
run_case douyin          "UNITY_DOUYIN_MINIGAME"                                      || fails=$((fails+1))
run_case douyin-alias    "DOUYINMINIGAME"                                             || fails=$((fails+1))
run_case webgl           "UNITY_WEBGL"                                                || fails=$((fails+1))
run_case webgl-editor    "UNITY_WEBGL UNITY_EDITOR"                                   || fails=$((fails+1))
run_case wechat-webgl    "UNITY_WECHAT_MINI_GAME UNITY_WEBGL"                          || fails=$((fails+1))
run_case douyin-webgl    "UNITY_DOUYIN_MINIGAME UNITY_WEBGL"                           || fails=$((fails+1))
run_case all-three       "UNITY_WECHAT_MINI_GAME UNITY_DOUYIN_MINIGAME UNITY_WEBGL"    || fails=$((fails+1))

rm -rf "$OUT"
if [ "$fails" -ne 0 ]; then
  echo "平台桥接编译门禁失败：$fails 个组合未通过" >&2
  exit 1
fi
echo "平台桥接编译门禁通过：10/10 组合 0 error"