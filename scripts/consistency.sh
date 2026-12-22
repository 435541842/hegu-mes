#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "$0")/env.sh"
export MES_API_DOCS=0 PORT=5386 MES_TEST=1 BASE=http://127.0.0.1:5386
mkdir -p .local
if curl -sf "$BASE/health/live" >/dev/null; then echo "5386 端口已占用"; exit 1; fi
log=$(mktemp "$ROOT/.local/consistency-XXXXXX")
bash scripts/start.sh >"$log" 2>&1 &
server=$!
trap 'kill "$server" 2>/dev/null || true; wait "$server" || true' EXIT
for i in {1..160}; do
  if ! kill -0 "$server" 2>/dev/null; then tail -20 "$log"; exit 1; fi
  if grep -Eq '^MES_TEST_SCHEMA=test_[0-9a-f]{32}$' "$log" && curl -sf "$BASE/health/worker" >/dev/null; then break; fi
  sleep 0.5
done
kill -0 "$server"
[[ $(cat .local/server-5386.pid) == "$server" ]]
grep -Eq '^MES_TEST_SCHEMA=test_[0-9a-f]{32}$' "$log"
curl -fsS "$BASE/health/worker"
export PATH="$ROOT/.local/pgtools/dist/bin:$PATH"
export PGPASSWORD="$(cat .local/dbpass)"
node web/consistency.mjs "$log"
if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/consistency-offline.mjs; fi
