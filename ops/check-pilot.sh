#!/usr/bin/env bash
# Read only. Use the two direct nodes, not a load-balanced address.
set -euo pipefail
[[ $# == 5 && "$1" =~ ^[1-9][0-9]*$ ]] || { echo '用法 bash ops/check-pilot.sh 产线编号 A厂内 A远程 B厂内 B远程' >&2; exit 2; }
export MES_EXPECT_PILOT_LINE="$1" MES_CHECK_WORKER=1
shift
python3 -B - "$@" <<'PY'
from urllib.parse import urlsplit
import sys
routes=[urlsplit(s) for s in sys.argv[1:]]
if not all(u.scheme=='https' and u.hostname and not u.username and not u.password
           and u.path in ('','/') and not u.query and not u.fragment for u in routes):
    sys.exit("只允许不含凭据的 HTTPS 节点入口")
if len({(u.hostname,u.port or 443) for u in routes})!=4:
    sys.exit("请提供四个不同的厂内和远程端点")
PY
probe="$(dirname "$0")/check-entry.sh"
bash "$probe" "$1" "$2"
bash "$probe" "$3" "$4"
echo "两个节点的入口与 Worker 心跳检查通过，试点基线为 ${MES_EXPECT_PILOT_LINE} 号线，请另查灰度授权"
