#!/usr/bin/env bash
set -eu
source "$(dirname "$0")/env.sh"
pg="$ROOT/.local/node_modules/@embedded-postgres/darwin-arm64/native/bin"
if [[ ! -x "$pg/initdb" && -x "$ROOT/.local/pgtools/dist/bin/initdb" ]]; then pg="$ROOT/.local/pgtools/dist/bin"; fi
if [[ ! -x "$pg/initdb" ]]; then pg="$(pg_config --bindir)"; fi
export PGDATA="$ROOT/.local/pgdata"
if [[ "$HEGU_TEST_PORT" == 55447 ]]; then
  [[ -f .local/ci-sandbox && ! -L "$PGDATA" ]] || { echo 'CI 必须使用独立工作区'; exit 2; }
fi
if [[ "${1:-}" == stop ]]; then "$pg/pg_ctl" -m fast stop; exit; fi
mkdir -p .local
umask 077
if [[ ! -e .local/dbpass ]]; then openssl rand -hex 24 > .local/dbpass; fi
if [[ ! -e "$PGDATA/PG_VERSION" ]]; then
 "$pg/initdb" -U hegu --pwfile=.local/dbpass --locale=C -E UTF8 --auth=scram-sha-256 -D "$PGDATA"
fi
if ! "$pg/pg_ctl" status >/dev/null; then
 "$pg/pg_ctl" -l "$ROOT/.local/postgres.log" -o "-h 127.0.0.1 -p $HEGU_TEST_PORT -k '' -c timezone=Asia/Shanghai" -w start
fi
