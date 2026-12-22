#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "$0")/env.sh"
export MES_API_DOCS=0 PORT=5381 MES_TEST=1 BASE=http://127.0.0.1:5381
mkdir -p .local
if curl -sf "$BASE/health/live" >/dev/null; then echo "5381 端口已占用"; exit 1; fi
log=$(mktemp "$ROOT/.local/notify-XXXXXX")
export MES_NOTIFY_TARGETS='[{"factory":"MAIN","key":"WX","channel":"企业微信","url":"http://127.0.0.1:5397/wecom?key=mock-key"},{"factory":"MAIN","key":"DING","channel":"钉钉","url":"http://127.0.0.1:5397/ding","secret":"mock-ding"},{"factory":"MAIN","key":"SMS","channel":"短信","url":"http://127.0.0.1:5397/sms","secret":"mock-sms-gateway-authorization","to":"test-duty"},{"factory":"MAIN","key":"MAIL","channel":"邮件","host":"127.0.0.1","port":5398,"from":"test@mes.invalid","to":"duty@mes.invalid"}]'
bash scripts/start.sh >"$log" 2>&1 &
server=$!
trap 'kill "$server" 2>/dev/null || true; wait "$server" || true' EXIT
for i in {1..160}; do
  if ! kill -0 "$server" 2>/dev/null; then tail -20 "$log"; exit 1; fi
  if grep -Eq '^MES_TEST_SCHEMA=test_[0-9a-f]{32}$' "$log" && curl -sf "$BASE/health/worker" >/dev/null; then break; fi
  sleep 0.5
done
kill -0 "$server"
[[ $(cat .local/server-5381.pid) == "$server" ]]
grep -Eq '^MES_TEST_SCHEMA=test_[0-9a-f]{32}$' "$log"
curl -fsS "$BASE/health/worker"
export PATH="$ROOT/.local/pgtools/dist/bin:$PATH"
export PGPASSWORD="$(cat .local/dbpass)"
node web/notifications.mjs "$log"
