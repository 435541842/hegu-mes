#!/usr/bin/env bash
# Read-only checks from an approved site address. TLS validation stays enabled.
set -euo pipefail
[[ $# == 2 && "$1" == https://* && "$2" == https://* && "$1" != "$2" ]] || { echo '用法 bash ops/check-entry.sh 厂内HTTPS地址 远程HTTPS地址' >&2; exit 2; }
probe(){
  curl -q --proto '=https' --connect-timeout 3 --max-time 9 -fsS "$@"
}
verify(){
  local url="${1%/}" local_flag="$2" session worker
  for path in live ready; do
    [[ $(probe -o /dev/null -w '%{http_code}' "$url/health/$path") == 204 ]] || return 1
  done
  probe -D - -o /dev/null "$url/health/ready" | tr -d '\r' | grep -iFx 'X-Mes-Release: 8.1.0' >/dev/null || { echo "应用版本不符 $url" >&2; exit 1; }
  if [[ -n "${MES_EXPECT_PILOT_LINE:-}" ]]; then
    [[ "$MES_EXPECT_PILOT_LINE" =~ ^(0|[1-9][0-9]*)$ ]] || exit 2
    probe -D - -o /dev/null "$url/health/ready" | tr -d '\r' | grep -iFx "X-Mes-Pilot-Line: $MES_EXPECT_PILOT_LINE" >/dev/null || { echo "入口试点范围不符 $url" >&2; exit 1; }
  fi
  if [[ "${MES_CHECK_WORKER:-0}" == 1 ]]; then
    [[ $(probe -o /dev/null -w '%{http_code}' "$url/health/worker") == 204 ]] || return 1
  fi
  session=$(probe "$url/api/v1/session")
  [[ "$session" == *'"demo":false'* && "$session" == *'"onsite":'"$local_flag"* ]] || { echo "入口角色或演示模式不符 $url" >&2; exit 1; }
  worker=$(probe "$url/sw.js")
  [[ "$worker" == *'/assets/decode-'* ]] || { echo "扫码离线资源清单缺失 $url" >&2; exit 1; }
  echo "入口探测通过 $url"
}
verify "$1" true
verify "$2" false
