#!/usr/bin/env bash
#
# 联机初始化的库内自证：NextAsset 自己的联机全链能不能跑。
#
#   Tools/ci/online-check.sh
#   UNITY=/path/to/Unity Tools/ci/online-check.sh
#
# 这条脚本证明的是行为，不只是结构：
#   1. PackageBootstrapOperation 能对着本地 HTTP 服务走完「版本 -> 包哈希 -> 清单 -> 建包」
#   2. 清单哈希不符时失败且不建包、不落地
#   3. 按标签构造的下载器把包体真的下了下来、落进沙盒、字节与远端一致
#   4. 第二次构造下载器时本地已最新，任务数为 0
#
# 它证明不了：真机平台行为（WebGL / 小游戏）、加密、CDN 鉴权、多包与灰度。
# 这些用例不依赖构建产物：清单与包体由用例自己造，服务在内存里，所以它可以在任何
# 机器上跑，不受采集配置与本机缓存影响。
set -uo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
REPO_ROOT="$(cd "$HERE/../.." && pwd)"
UNITY="${UNITY:-/Applications/Unity/Unity.app/Contents/MacOS/Unity}"

WORK="$(mktemp -d "${TMPDIR:-/tmp}/nextasset-online.XXXXXX")"

note() { printf '[online] %s\n' "$*"; }
die()  { printf '[online] FAIL: %s\n' "$*" >&2; exit 1; }

[ -x "$UNITY" ] || die "Unity 不存在或不可执行：$UNITY"

RESULTS="$WORK/results.xml"
note "运行播放模式用例（PlayMode）"
"$UNITY" -batchmode -nographics -projectPath "$REPO_ROOT" \
  -runTests -testPlatform PlayMode \
  -testFilter NextAsset.Download.Online.OnlineBootstrapTests \
  -testResults "$RESULTS" \
  -logFile "$WORK/tests.log" >/dev/null 2>&1
tests_status=$?

# 编译错误会让整个运行以非零退出且不产出结果文件：先把 error CS 打出来，别让人去翻日志。
grep -E "error CS" "$WORK/tests.log" | head -20 >&2 || true

[ -f "$RESULTS" ] || die "没有产出测试结果文件（exit=${tests_status}），日志：$WORK/tests.log"

summary="$(python3 - "$RESULTS" <<'PY'
import sys, xml.etree.ElementTree as ET
root = ET.parse(sys.argv[1]).getroot()
run = root.find('test-run') if root.tag != 'test-run' else root
print(run.get('total'), run.get('passed'), run.get('failed'), run.get('skipped'))
PY
)"
read -r total passed failed skipped <<< "$summary"
printf '[online] total=%s passed=%s failed=%s skipped=%s\n' "$total" "$passed" "$failed" "$skipped"

# 断言必须能失败，而 failed=0 有两个假绿来源，都要单独挡：
#   1. total=0：过滤器没匹配上任何用例（改名、asmdef 没引用都会这样）
#   2. skipped 吃掉全部用例：Assert.Ignore / [UnityPlatform] 会把用例降级成 Skip，
#      那时 total=3 passed=0 failed=0 skipped=3 同样成立
[ "${total:-0}" -gt 0 ] || die "没有任何用例被执行（过滤器可能失配）：$RESULTS"
[ "${skipped:-0}" -lt "${total:-0}" ] || die "全部用例被跳过（${skipped}/${total}），没有任何行为被验证：$RESULTS"
[ "${passed:-0}" -gt 0 ] || die "没有一条用例真正通过（passed=0）：$RESULTS"
[ "${failed:-1}" = "0" ] || {
  grep -E "<failure>" "$RESULTS" | head -10 >&2 || true
  die "用例未通过。日志：$WORK/tests.log"
}

note "PASSED：联机初始化与包体下载端到端可用"
