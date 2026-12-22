#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "$0")/env.sh"
umask 077
export PATH="$ROOT/.local/ha-env/bin:$ROOT/.local/haproxy-3.2.4:$ROOT/.local/etcd-v3.5.21-darwin-arm64:$ROOT/.local/pgtools/dist/bin:$ROOT/.local/node_modules/@embedded-postgres/darwin-arm64/native/bin:$PATH"
for bin in patroni etcd haproxy postgres pg_basebackup pg_controldata pg_isready pg_rewind pg_waldump pg_ctl psql; do
  command -v "$bin" >/dev/null || { echo "缺少演练工具 $bin"; exit 1; }
done
dotnet build Hegu.MES.sln -m:1 --no-restore --disable-build-servers
exec python3 -u tests/auto_ha.py
