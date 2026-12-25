#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "$0")/env.sh"
mkdir -p "$ROOT/.local"
bundle=$(mktemp -d "$ROOT/.local/mes-7.6.0-XXXXXX")
npm --prefix web run build
dotnet publish -m:1 src/Hegu.MES.Api/Hegu.MES.Api.csproj --no-restore --disable-build-servers -c Release -p:UseAppHost=false -p:DebugType=None -o "$bundle"
dotnet publish src/Hegu.MES.Worker/Hegu.MES.Worker.csproj -m:1 --no-restore --disable-build-servers -c Release -p:UseAppHost=false -p:DebugType=None -o "$bundle/worker"
test -s "$bundle/worker/Hegu.MES.Worker.dll"
test -s "$bundle/Hegu.MES.Api.dll"
test -s "$bundle/BitMiracle.LibJpeg.NET.dll"
test -s "$bundle/Hegu.MES.Domain.dll"
test -s "$bundle/Hegu.MES.Application.dll"
test -s "$bundle/Hegu.MES.Infrastructure.dll"
grep -Fq '"Hegu.MES.Worker/7.6.0"' "$bundle/worker/Hegu.MES.Worker.deps.json"
grep -Fq '"Hegu.MES.Api/7.6.0"' "$bundle/Hegu.MES.Api.deps.json"
for assembly in Otp.NET Microsoft.AspNetCore.Authentication.OpenIdConnect Microsoft.Bcl.Cryptography FluentValidation Microsoft.AspNetCore.OpenApi Scalar.AspNetCore Serilog.Sinks.Console; do
  test -s "$bundle/$assembly.dll"
done
test -s "$bundle/worker/Serilog.Sinks.Console.dll"
test -s "$bundle/wwwroot/index.html"
grep -q '/assets/decode-' "$bundle/wwwroot/sw.js"
mkdir "$bundle/ops"
cp ops/{preflight.py,capacity.py,check-consumption.sql,mes-collector@.service,modbus.example.json,meter.example.json,notify.example.json,scale.example.json,check-entry.sh,check-pilot.sh,sign-pda.sh,mes-pilot-check.service,deploy.py,mes.service,mes-worker.service,mes.env.example,backup.sh,restore-check.sh,mes-backup.service,mes-backup.timer,continuity.py,wal.py,quarantine.sql,mes-recovery*.service,mes-recovery*.timer} "$bundle/ops/"
cp -R ops/monitoring "$bundle/ops/"
for root in "$bundle" "$bundle/worker"; do
  test -s "$root/OpenTelemetry.Exporter.OpenTelemetryProtocol.dll"
done
cp -R docs "$bundle/"
cd "$bundle"
if command -v sha256sum >/dev/null; then hash=(sha256sum); else hash=(shasum -a 256); fi
(cd "$ROOT/src/Hegu.MES.Infrastructure/Persistence"; LC_ALL=C; export LC_ALL; "${hash[@]}" schema.sql Migrations/*.sql) > SCHEMA256
find . -type f ! -name SHA256 -exec "${hash[@]}" {} + > SHA256
"${hash[@]}" -c SHA256 >/dev/null
COPYFILE_DISABLE=1 tar -czf "$bundle.tar.gz" .
echo "已生成并校验 $bundle.tar.gz"
