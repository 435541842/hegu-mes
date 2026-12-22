#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "$0")/env.sh"
bash scripts/db.sh
export HEGU_TEST_PG=1 HEGU_TEST_PG_PASSWORD="$(cat .local/dbpass)"
dotnet test Hegu.MES.sln -m:1 --no-restore --disable-build-servers
