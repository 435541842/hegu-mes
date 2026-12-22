#!/usr/bin/env bash
set -eu
source "$(dirname "$0")/env.sh"
bash scripts/db.sh
export MES_DB="Host=127.0.0.1;Port=$HEGU_TEST_PORT;Database=postgres;Username=hegu;Password=$(cat .local/dbpass);Timezone=Asia/Shanghai"
export MES_WORKER_DLL="$ROOT/src/Hegu.MES.Worker/bin/Debug/net10.0/Hegu.MES.Worker.dll"
export MES_DEMO=1 ASPNETCORE_URLS="http://127.0.0.1:${PORT:-5280}"
if [[ ! -f src/Hegu.MES.Api/wwwroot/index.html ]]; then npm --prefix web run build; fi
export Logging__LogLevel__Default=Warning
if [[ "$HEGU_TEST_PORT" != 55447 || ! -f .local/ci-built ]]; then
  dotnet build Hegu.MES.sln -m:1 --no-restore --disable-build-servers
fi
echo $$ > ".local/server-${PORT:-5280}.pid"
cd src/Hegu.MES.Api
exec dotnet bin/Debug/net10.0/Hegu.MES.Api.dll
