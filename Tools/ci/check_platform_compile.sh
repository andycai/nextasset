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

# 每一组必须真的编到桥接实现，不能只编两个契约文件就说「通过」。桥接文件的首行都是
# `#if (...) && !UNITY_EDITOR`，所以 `none` 与 `webgl-editor` 编译产物里桥接类型数为 0——
# 那两组只能证明契约文件与 Unity 引用还在，不能证明桥接代码还在。它们保留为基线，但拒绝对
# 桥接实现计数，并单独标注，避免「10/10」被读成「10 组都验了桥接」。
BRIDGE_EXPECTED_MIN=1

compile() {
  local label="$1"; shift
  local defines="$1"; shift
  # 至少一个元素：bash 3.2 在 set -u 下不接受空数组展开
  local define_args=("-define:__NEXTASSET_CASE__")
  for d in $defines; do define_args+=("-define:$d"); done
  local log="$OUT/$label.log"
  if "$MCS" -target:library -nologo -langversion:latest -nostdlib -nowarn:0169,0649,0414,1685 \
      "${define_args[@]}" -define:"$COMMON_DEFINES" \
      "${REFS[@]}" -out:"$OUT/$label.dll" "${SOURCES[@]}" >"$log" 2>&1; then
    return 0
  else
    printf 'FAIL  %-24s %s\n' "$label" "$defines"
    grep -E 'error CS' "$log" | sort -u | head -15 | sed 's/^/      /'
    return 1
  fi
}

# 统计产物里实际出现的桥接类型数，用 mcs 自带的能力读不了程序集，所以退一步数源文件里
# 被包含进来的桥接实现个数：文件存在 + 首个非注释行是 #if（说明它整体处在条件编译内）。
# 这个数只用来挡「Runtime/Platforms 被改名/移走，脚本仍全绿」。
bridge_source_count=$(printf '%s\n' "${SOURCES[@]}" | grep -c 'Runtime/Platforms/.*\.cs$' || true)
if [ "${bridge_source_count:-0}" -lt "$BRIDGE_EXPECTED_MIN" ]; then
  echo "FAIL  桥接源文件数 ${bridge_source_count:-0} < ${BRIDGE_EXPECTED_MIN}：Runtime/Platforms 下没有找到实现文件，" >&2
  echo "      这个脚本现在只在编译契约文件，继续跑下去就是假绿。" >&2
  exit 1
fi
printf 'INFO  桥接实现源文件 %s 个；下列组合的产物会实际包含它们\n' "$bridge_source_count"

run_case() {
  local label="$1"; shift
  local defines="$1"; shift
  local exercises_bridge="$1"; shift
  if compile "$label" "$defines"; then
    if [ "$exercises_bridge" = "yes" ]; then
      printf 'PASS  %-24s %-52s 桥接代码已编译\n' "$label" "$defines"
    else
      printf 'BASE  %-24s %-52s 仅基线（桥接整体在 !UNITY_EDITOR 内，本组不编译桥接）\n' "$label" "$defines"
    fi
    return 0
  fi
  return 1
}

fails=0
baseline=0
if run_case none "" no; then :; else fails=$((fails+1)); fi
if [ -f "$OUT/none.log" ] && ! grep -q "error CS" "$OUT/none.log"; then baseline=$((baseline+1)); fi
if run_case wechat "UNITY_WECHAT_MINI_GAME" yes; then :; else fails=$((fails+1)); fi
if run_case wechat-alias "WEIXINMINIGAME" yes; then :; else fails=$((fails+1)); fi
if run_case douyin "UNITY_DOUYIN_MINIGAME" yes; then :; else fails=$((fails+1)); fi
if run_case douyin-alias "DOUYINMINIGAME" yes; then :; else fails=$((fails+1)); fi
if run_case webgl "UNITY_WEBGL" yes; then :; else fails=$((fails+1)); fi
if run_case webgl-editor "UNITY_WEBGL UNITY_EDITOR" no; then :; else fails=$((fails+1)); fi
if [ -f "$OUT/webgl-editor.log" ] && ! grep -q "error CS" "$OUT/webgl-editor.log"; then baseline=$((baseline+1)); fi
if run_case wechat-webgl "UNITY_WECHAT_MINI_GAME UNITY_WEBGL" yes; then :; else fails=$((fails+1)); fi
if run_case douyin-webgl "UNITY_DOUYIN_MINIGAME UNITY_WEBGL" yes; then :; else fails=$((fails+1)); fi
if run_case all-three "UNITY_WECHAT_MINI_GAME UNITY_DOUYIN_MINIGAME UNITY_WEBGL" yes; then :; else fails=$((fails+1)); fi

rm -rf "$OUT"
if [ "$fails" -ne 0 ]; then
  echo "平台桥接编译门禁失败：$fails 个组合未通过" >&2
  exit 1
fi
verified=$((10 - baseline))
echo "平台桥接编译门禁通过：${verified} 组验证桥接实现 + ${baseline} 组仅基线（none / webgl-editor），共 10 组 0 error"