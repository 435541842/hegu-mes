#!/usr/bin/env bash
# Self-contained production-mode TLS fixture. No existing database or provider is used.
set -euo pipefail
source "$(dirname "$0")/env.sh"
umask 077
export PATH="$ROOT/.local/pgtools/dist/bin:$PATH"
pg="$ROOT/.local/node_modules/@embedded-postgres/darwin-arm64/native/bin"
if [[ ! -x "$pg/initdb" && -x "$ROOT/.local/pgtools/dist/bin/initdb" ]]; then pg="$ROOT/.local/pgtools/dist/bin"; fi
if [[ ! -x "$pg/initdb" ]]; then pg="$(pg_config --bindir)"; fi
lab=$(mktemp -d "$ROOT/.local/identity-XXXXXX")
echo "认证验证目录 $lab"
export IDENTITY_LAB="$lab"
api=''
cleanup(){
  if [[ -n "$api" ]];then kill -TERM "$api" 2>/dev/null || true;wait "$api" || true;fi
  if [[ -e "$lab/db/postmaster.pid" ]];then "$pg/pg_ctl" -D "$lab/db" -m fast -w stop;fi
}
trap cleanup EXIT
for port in 5941 5942 5943 55448; do
  if (echo >/dev/tcp/127.0.0.1/"$port") 2>/dev/null; then echo "测试端口占用 $port";exit 1;fi
done
unset PGSERVICE PGHOSTADDR PGOPTIONS PGDATA
export PGUSER=lab PGHOST=127.0.0.1 PGPORT=55448 PGDATABASE=postgres
export PGPASSWORD="$(openssl rand -hex 22)"
echo "$PGPASSWORD" >"$lab/pw"
"$pg/initdb" -U lab --pwfile="$lab/pw" --auth=scram-sha-256 --locale=C -E UTF8 -D "$lab/db" >"$lab/init.log"
"$pg/pg_ctl" -D "$lab/db" -o "-h 127.0.0.1 -p 55448 -k '' -c timezone=Asia/Shanghai -c cluster_name=mes-recovery" -l "$lab/pg.log" -w start
export MES_DB="Host=127.0.0.1;Port=55448;Username=lab;Database=postgres;Password=$PGPASSWORD;Timezone=Asia/Shanghai;SSL Mode=Disable"
export MES_LOCAL_NETWORKS=127.0.0.1/32 MES_LOCAL_PORT=5941 MES_REMOTE_PORT=5942
export MES_API_DOCS=0 MES_DEMO=0 MES_TEST=0 MES_PASS_QC=$(openssl rand -hex 16) MES_PASS_ADMIN=$(openssl rand -hex 16) MES_PASS_VIEWER=$(openssl rand -hex 16)
export MES_TRANSFER_DIR="$lab/files" MES_KEY_DIR="$lab/keys" MES_KEY_CERT="$lab/tls.pfx" MES_KEY_PASSWORD=$(openssl rand -hex 20)
mkdir "$lab/keys" "$lab/files"
openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj /CN=localhost -addext subjectAltName=IP:127.0.0.1,DNS:localhost -addext basicConstraints=critical,CA:TRUE -keyout "$lab/tls.key" -out "$lab/tls.crt" 2>"$lab/cert.log"
openssl pkcs12 -export -inkey "$lab/tls.key" -in "$lab/tls.crt" -out "$MES_KEY_CERT" -passout env:MES_KEY_PASSWORD
export ASPNETCORE_Kestrel__Certificates__Default__Path="$MES_KEY_CERT" ASPNETCORE_Kestrel__Certificates__Default__Password="$MES_KEY_PASSWORD"
export ASPNETCORE_URLS='https://127.0.0.1:5941;https://127.0.0.1:5942'
export MES_OIDC_ORIGIN=https://127.0.0.1:5941 MES_OIDC_AUTHORITY=https://127.0.0.1:5943 MES_OIDC_CLIENT_ID=lab
export MES_OIDC_CA_FILE="$lab/tls.crt" MES_OIDC_SECRET_FILE="$lab/secret" MES_OIDC_USERS_FILE="$lab/users"
openssl rand -hex 24 >"$lab/secret"
echo '{"subject-68":"viewer"}' > "$lab/users"
export MES_DR_STATUS="$lab/status"
mkdir "$MES_DR_STATUS"
(cd src/Hegu.MES.Api; exec dotnet bin/Debug/net10.0/Hegu.MES.Api.dll) >"$lab/app.log" 2>&1 &
api=$!
for i in {1..120};do
  kill -0 "$api" || exit 1
  if curl --cacert "$lab/tls.crt" -fs "$MES_OIDC_ORIGIN/health/live" >/dev/null;then break;fi
  sleep 0.5
done
curl --cacert "$lab/tls.crt" -fsS "$MES_OIDC_ORIGIN/health/live"
NODE_EXTRA_CA_CERTS="$lab/tls.crt" node web/identity.mjs
