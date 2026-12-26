#!/usr/bin/env bash
set -eu
source "$(dirname "$0")/env.sh"
export MES_API_DOCS=1 PORT=5281 MES_TEST=1 BASE=http://127.0.0.1:5281
mkdir -p .local
# Financial fixtures require a clean price history and a new, unpaired demo line.
if [[ "${CORE_ONLY:-0}" == 0 && "${FINANCE_TEST:-0}" == 0 && "${SECURITY_DEVICE:-0}" == 0 ]]; then
  GROUP_TEST=1 FINANCE_TEST=1 bash scripts/test.sh
  bash scripts/consistency.sh
  bash scripts/evidence.sh
  FLOW_TEST=1 FINANCE_TEST=1 bash scripts/test.sh
  ERP_TEST=1 FINANCE_TEST=1 bash scripts/test.sh
  ENERGY_TEST=1 FINANCE_TEST=1 bash scripts/test.sh
  PERIOD_TEST=1 FINANCE_TEST=1 bash scripts/test.sh
  SMART_TEST=1 FINANCE_TEST=1 bash scripts/test.sh
  IO_TEST=1 FINANCE_TEST=1 bash scripts/test.sh
  OVERVIEW_TEST=1 FINANCE_TEST=1 bash scripts/test.sh
  HR_TEST=1 FINANCE_TEST=1 bash scripts/test.sh
  APS_TEST=1 FINANCE_TEST=1 bash scripts/test.sh
  PLM_TEST=1 FINANCE_TEST=1 bash scripts/test.sh
  QMS_TEST=1 FINANCE_TEST=1 bash scripts/test.sh
  FINANCE_TEST=1 bash scripts/test.sh
fi
if [[ "${PERIOD_TEST:-0}" == 1 ]]; then
  export ERP_TEST_KEY=$(node -e "console.log(require('node:crypto').randomBytes(32).toString('hex'))")
  export MES_ERP_COST_DIGEST=$(node -e "console.log(require('node:crypto').createHash('sha256').update(process.env.ERP_TEST_KEY).digest('hex'))")
fi
if [[ "${SMART_TEST:-0}" == 1 ]]; then
  export WH_TEST_KEY=$(node -e "console.log(require('node:crypto').randomBytes(32).toString('hex'))")
  export MES_WMS_GATEWAYS=$(node -e "const digest=require('node:crypto').createHash('sha256').update(process.env.WH_TEST_KEY).digest('hex');console.log(JSON.stringify(['AGV','电子标签','RFID'].map(channel=>({warehouse:'中央仓',channel,digest}))))")
fi
if [[ "${ERP_TEST:-0}" == 1 ]]; then
  export MES_ERP_TARGETS=$(node -e "console.log(JSON.stringify([{client:'PUSH',url:'http://127.0.0.1:5297/erp',token:require('node:crypto').randomBytes(24).toString('hex')}]))")
fi
# A stale server can answer readiness before the new process has bound its port.
if curl -s --max-time 2 "$BASE/health/live" -o /dev/null; then
  echo "5281 端口已有服务，停止本次测试以免混用架构" >&2
  exit 1
fi
bash scripts/start.sh > .local/test-server.log 2>&1 &
server=$!
trap 'kill "$server" 2>/dev/null || true; wait "$server" || true' EXIT
for i in {1..300}; do
  if ! kill -0 "$server" 2>/dev/null; then tail -40 .local/test-server.log; exit 1; fi
  if grep -Eq '^MES_TEST_SCHEMA=test_[0-9a-f]{32}$' .local/test-server.log && [[ -f .local/server-5281.pid ]] && [[ $(cat .local/server-5281.pid) == "$server" ]] && curl -sf "$BASE/api/v1/session" >/dev/null; then break; fi
  sleep 0.4
done
kill -0 "$server"
grep -Eq '^MES_TEST_SCHEMA=test_[0-9a-f]{32}$' .local/test-server.log
[[ $(cat .local/server-5281.pid) == "$server" ]]
curl -fsS "$BASE/api/v1/session" >/dev/null || { echo "测试服务启动超时"; exit 1; }
if [[ "${LAB_TEST:-0}" == 1 ]]; then
  node tests/lab.mjs
  if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/lab.mjs; fi
  exit 0
fi
if [[ "${BULK_STOCK_TEST:-0}" == 1 ]]; then
  node tests/engine.mjs
  if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/bulkStock.mjs; fi
  exit 0
fi
if [[ "${ENGINE_TEST:-0}" == 1 ]]; then
  node tests/engine.mjs
  if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/engine.mjs; fi
  exit 0
fi
if [[ "${PROCESS_TEST:-0}" == 1 ]]; then
  node tests/process.mjs
  if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/process.mjs; fi
  exit 0
fi
if [[ "${WEIGH_TEST:-0}" == 1 ]]; then
  node tests/weighing.mjs
  schema=$(sed -n 's/^MES_TEST_SCHEMA=//p' .local/test-server.log)
  [[ "$schema" =~ ^test_[0-9a-f]{32}$ ]]
  PATH="$ROOT/.local/pgtools/dist/bin:$PATH" PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f tests/weighing-audit.sql
  if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/weighing.mjs; fi
  exit 0
fi
if [[ "${WORKSPACE_TEST:-0}" == 1 || "${FLOW_TEST:-0}" == 1 ]];then
  PATH="$ROOT/.local/pgtools/dist/bin:$PATH" PGPASSWORD="$(cat .local/dbpass)" node tests/analytics.mjs
  PATH="$ROOT/.local/pgtools/dist/bin:$PATH" PGPASSWORD="$(cat .local/dbpass)" node tests/governance.mjs
  node tests/desk.mjs
  node tests/messages.mjs
  node tests/workspace.mjs
  if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/workspace.mjs; node web/messages.mjs; node web/desk.mjs; node web/analytics.mjs; node web/governance.mjs; fi
  if [[ "${WORKSPACE_TEST:-0}" == 1 ]]; then exit 0;fi
fi
if [[ "${FLOW_TEST:-0}" == 1 ]];then
  for i in {1..50}; do
    if curl -fs "$BASE/health/worker" >/dev/null;then break;fi
    sleep 0.2
  done
  curl -fsS "$BASE/health/worker" >/dev/null
  node tests/launch.mjs
  node tests/workflow.mjs
  schema=$(sed -n 's/^MES_TEST_SCHEMA=//p' .local/test-server.log)
  [[ "$schema" =~ ^test_[0-9a-f]{32}$ ]]
  export PATH="$ROOT/.local/pgtools/dist/bin:$PATH"
  PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f tests/workflow-timeout.sql
  for i in {1..24};do
    count=$(PGPASSWORD="$(cat .local/dbpass)" psql -XAtqw -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -c "select count(*) from $schema.wf_history h join $schema.wf_cases c using(ticket) where h.decision='超时催办' and c.status='待审批'")
    [[ "$count" == 1 ]] && break
    sleep 1
  done
  [[ "$count" == 1 ]] || { echo '未检测到唯一的超时催办';exit 1; }
  echo 'Workflow immutable records, timeout and no automatic approval passed' 
  if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/launch.mjs; node web/workflow.mjs; fi
  exit 0
fi
if [[ "${ERP_TEST:-0}" == 1 ]];then
  node tests/erp.mjs
  if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/erp.mjs; fi
  exit 0
fi
if [[ "${GROUP_TEST:-0}" == 1 ]]; then
  schema=$(sed -n 's/^MES_TEST_SCHEMA=//p' .local/test-server.log)
  [[ "$schema" =~ ^test_[0-9a-f]{32}$ ]]
  node tests/group.mjs create
  export MES_DB="Host=127.0.0.1;Port=$HEGU_TEST_PORT;Database=postgres;Username=hegu;Password=$(cat .local/dbpass);Timezone=Asia/Shanghai;Search Path=$schema"
  export MES_WORKER_DLL="$ROOT/src/Hegu.MES.Worker/bin/Debug/net10.0/Hegu.MES.Worker.dll"
  export MES_FACTORY_CODE=EAST MES_DEMO=1 MES_TEST=0 ASPNETCORE_URLS=http://127.0.0.1:5286
  (cd src/Hegu.MES.Api; exec dotnet bin/Debug/net10.0/Hegu.MES.Api.dll) >.local/group-server.log 2>&1 &
  plant=$!
  trap 'kill "$plant" "$server" 2>/dev/null || true; wait "$plant" || true;wait "$server" || true' EXIT
  for i in {1..70};do
    kill -0 "$plant" || { tail -8 .local/group-server.log; exit 1; }
    if curl -sf "$ASPNETCORE_URLS/api/v1/session" >/dev/null;then break;fi
    sleep .25
  done
  node tests/group.mjs verify
  node tests/extensions.mjs
  PATH="$ROOT/.local/pgtools/dist/bin:$PATH" PGPASSWORD="$(cat .local/dbpass)" node tests/automation.mjs
  node tests/business-pages.mjs
  node tests/mdm.mjs
  node tests/pda.mjs
  if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/industry.mjs; node web/extensions.mjs; node web/automation.mjs; node web/business-pages.mjs; node web/mdm.mjs; node web/group.mjs; node web/pda.mjs; fi
  exit 0
fi
if [[ "${FINANCE_TEST:-0}" == 1 ]]; then
  if [[ "${PERIOD_TEST:-0}" == 1 || "${ENERGY_TEST:-0}" == 1 ]]; then
    schema=$(sed -n 's/^MES_TEST_SCHEMA=//p' .local/test-server.log)
    [[ "$schema" =~ ^test_[0-9a-f]{32}$ ]]
    run_period_fixture(){
      PGPASSWORD="$(cat .local/dbpass)" "$ROOT/.local/pgtools/dist/bin/psql" -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f "$1"
    }
    run_period_fixture tests/period.sql
    if [[ "${ENERGY_TEST:-0}" == 1 ]]; then
      run_period_fixture tests/energy.sql
      node tests/energy.mjs
      run_period_fixture tests/energy-audit.sql
      if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/energy.mjs; fi
      exit 0
    fi
    node tests/period.mjs
    if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/period.mjs; fi
    run_period_fixture tests/period-audit.sql
    exit 0
  fi
  if [[ "${SMART_TEST:-0}" == 1 ]]; then
    node tests/smart-storage.mjs
    if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/smart-storage.mjs; fi
    schema=$(sed -n 's/^MES_TEST_SCHEMA=//p' .local/test-server.log)
    [[ "$schema" =~ ^test_[0-9a-f]{32}$ ]]
    PGPASSWORD="$(cat .local/dbpass)" "$ROOT/.local/pgtools/dist/bin/psql" -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f tests/wms-audit.sql -f tests/smart-storage.sql
    exit 0
  fi
  if [[ "${IO_TEST:-0}" == 1 ]]; then
    node tests/telemetry.mjs
    schema=$(sed -n 's/^MES_TEST_SCHEMA=//p' .local/test-server.log)
    [[ "$schema" =~ ^test_[0-9a-f]{32}$ ]]
    export PATH="$ROOT/.local/pgtools/dist/bin:$PATH"
    PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f tests/telemetry-audit.sql
    if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/telemetry.mjs; fi
    exit 0
  fi
  if [[ "${OVERVIEW_TEST:-0}" == 1 ]]; then
    export PATH="$ROOT/.local/pgtools/dist/bin:$PATH"
    schema=$(sed -n 's/^MES_TEST_SCHEMA=//p' .local/test-server.log)
    [[ "$schema" =~ ^test_[0-9a-f]{32}$ ]]
    PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f tests/overview.sql
    node tests/overview.mjs
    if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/overview.mjs; fi
    PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f tests/decisions.sql
    node tests/decisions.mjs
    if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/decisions.mjs; fi
    exit 0
  fi
  if [[ "${HR_TEST:-0}" == 1 ]]; then
    export PATH="$ROOT/.local/pgtools/dist/bin:$PATH"
    schema=$(sed -n 's/^MES_TEST_SCHEMA=//p' .local/test-server.log)
    [[ "$schema" =~ ^test_[0-9a-f]{32}$ ]]
    PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f tests/workforce.sql
    node tests/workforce.mjs
    if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/workforce.mjs; fi
    exit 0
  fi
  if [[ "${APS_TEST:-0}" == 1 ]]; then
    node tests/aps.mjs
    if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/aps.mjs; fi
    export PATH="$ROOT/.local/pgtools/dist/bin:$PATH"
    if command -v psql >/dev/null; then
      schema=$(sed -n 's/^MES_TEST_SCHEMA=//p' .local/test-server.log)
      [[ "$schema" =~ ^test_[0-9a-f]{32}$ ]]
      PGPASSWORD="$(cat .local/dbpass)" node tests/aps-load.mjs "$schema"
    fi
    exit 0
  fi
  if [[ "${PLM_TEST:-0}" == 1 ]]; then
    node tests/development.mjs
    node tests/development-import.mjs
    if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/development.mjs; fi
    export PATH="$ROOT/.local/pgtools/dist/bin:$PATH"
    if command -v psql >/dev/null; then
      schema=$(sed -n 's/^MES_TEST_SCHEMA=//p' .local/test-server.log)
      [[ "$schema" =~ ^test_[0-9a-f]{32}$ ]]
      PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f tests/development-audit.sql
    fi
    exit 0
  fi
  if [[ "${QMS_TEST:-0}" == 1 ]]; then
    node tests/quality.mjs
    if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/quality.mjs; fi
    export PATH="$ROOT/.local/pgtools/dist/bin:$PATH"
    if command -v psql >/dev/null; then
      schema=$(sed -n 's/^MES_TEST_SCHEMA=//p' .local/test-server.log)
      [[ "$schema" =~ ^test_[0-9a-f]{32}$ ]]
      PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f tests/quality-audit.sql
      node tests/quality-expiry.mjs
    fi
    exit 0
  fi
  node tests/equipment.mjs
  if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/equipment.mjs; fi
  node tests/finance.mjs
  if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/finance.mjs; fi
  node tests/sales.mjs
  if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/sales.mjs; fi
  node tests/wms.mjs
  if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/wms.mjs; fi
  export PATH="$ROOT/.local/pgtools/dist/bin:$PATH"
  if command -v psql >/dev/null; then
    schema=$(sed -n 's/^MES_TEST_SCHEMA=//p' .local/test-server.log)
    [[ "$schema" =~ ^test_[0-9a-f]{32}$ ]]
    PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f tests/sales-audit.sql -f tests/wms-audit.sql -f tests/equipment-audit.sql
  fi
  exit 0
fi
if [[ "${SECURITY_DEVICE:-0}" == 1 ]]; then
  node tests/security.mjs
  if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/security.mjs; fi
  exit 0
fi
node tests/platform.mjs
node tests/integration.mjs
node tests/access.mjs
node tests/sync.mjs
schema=$(sed -n 's/^MES_TEST_SCHEMA=//p' .local/test-server.log)
[[ "$schema" =~ ^test_[0-9a-f]{32}$ ]]
export PATH="$ROOT/.local/pgtools/dist/bin:$PATH"
if command -v psql >/dev/null; then
  PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f tests/shifts.sql
  PGPASSWORD="$(cat .local/dbpass)" PGOPTIONS='-c client_min_messages=warning' psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v upgrade="${schema}_upgrade" -f tests/upgrade.sql
  if [[ "${LEDGER_LOAD:-0}" == 1 ]]; then
    PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -f tests/operations-load.sql
    PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v ledger_schema="${schema}_ledger" -f tests/ledger-load.sql
  fi
  export SHIFT_FIXTURES=1
else
  echo '没有 psql 客户端，跳过历史跨班时间边界样本'
fi
node tests/shifts.mjs
node tests/corrections.mjs
node tests/pilot.mjs
if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/smoke.mjs; node web/pilot.mjs; fi
node tests/recalls.mjs
if [[ "${SHIFT_FIXTURES:-0}" == 1 ]]; then
 PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f tests/audit.sql
fi
if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/recalls.mjs; fi
if [[ "${SHIFT_FIXTURES:-0}" == 1 ]]; then
  PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f tests/whole-shift.sql
fi
node tests/operations.mjs
if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/operations.mjs; fi
node tests/supplier.mjs
if [[ "${SHIFT_FIXTURES:-0}" == 1 ]]; then
  PGPASSWORD="$(cat .local/dbpass)" psql -Xq -h 127.0.0.1 -p "$HEGU_TEST_PORT" -U hegu -d postgres -v ON_ERROR_STOP=1 -v schema="$schema" -f tests/supplier-audit.sql
fi
if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/supplier.mjs; fi
node tests/wip.mjs
if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/wip.mjs; fi
node tests/planning.mjs
if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/planning.mjs; fi
node tests/purchases.mjs
node tests/sourcing.mjs
if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/purchases.mjs; node web/sourcing.mjs; fi
if [[ "${SHIFT_FIXTURES:-0}" == 1 ]]; then
  PGPASSWORD="$(cat .local/dbpass)" node tests/transfers.mjs "$schema"
else
  node tests/transfers.mjs
fi
if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/transfers.mjs; fi
if [[ "${LEDGER_LOAD:-0}" == 1 && "${SHIFT_FIXTURES:-0}" == 1 ]]; then
  PGPASSWORD="$(cat .local/dbpass)" node tests/planning-load.mjs "$schema"
fi
node tests/security.mjs
if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/security.mjs; fi
if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/modules.mjs; fi
if [[ "${SHIFT_FIXTURES:-0}" == 1 ]]; then node tests/platform-fault.mjs "$schema"; fi
