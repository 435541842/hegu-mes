#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "$0")/env.sh"
export MES_API_DOCS=0 PORT=5402 MES_TEST=1 BASE=http://127.0.0.1:5402
mkdir -p .local
if curl -sf "$BASE/health/live" >/dev/null; then echo "5402 端口已占用"; exit 1; fi
for suite in acceptance rollout; do
if [[ "$suite" == rollout ]]; then
  export MES_PILOT_LINE=1
  export MES_NOTIFY_TARGETS='[{"factory":"MAIN","key":"LAB74","channel":"企业微信","url":"http://127.0.0.1:5396/rollout"}]'
else
  unset MES_PILOT_LINE MES_NOTIFY_TARGETS
fi
(
log=$(mktemp "$ROOT/.local/pilot-XXXXXX")
bash scripts/start.sh >"$log" 2>&1 &
server=$!
trap 'kill "$server" 2>/dev/null || true; wait "$server" || true' EXIT
for i in {1..160}; do
  if ! kill -0 "$server" 2>/dev/null; then tail -20 "$log"; exit 1; fi
  if grep -Eq '^MES_TEST_SCHEMA=test_[0-9a-f]{32}$' "$log" && curl -sf "$BASE/health/worker" >/dev/null; then break; fi
  sleep 0.5
done
kill -0 "$server"
[[ $(cat .local/server-5402.pid) == "$server" ]]
grep -Eq '^MES_TEST_SCHEMA=test_[0-9a-f]{32}$' "$log"
curl -fsS "$BASE/health/worker"
export PATH="$ROOT/.local/pgtools/dist/bin:$PATH"
export PGPASSWORD="$(cat .local/dbpass)"
if [[ "$suite" == rollout ]]; then
  node web/rollout.mjs "$log"
else
  node web/jointAcceptance.mjs "$log"
fi
)
done
