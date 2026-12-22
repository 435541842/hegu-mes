#!/usr/bin/env bash
set -eu
source "$(dirname "$0")/env.sh"
mkdir -p .local
if ! dotnet --list-sdks | grep -q '^10\.'; then
  echo '需要 .NET SDK 10，请配置 DOTNET_ROOT 或放入 .local/dotnet' >&2
  exit 1
fi
if [[ "$(uname -s)-$(uname -m)" == Darwin-arm64 ]]; then
  npm install --prefix .local --no-audit --no-fund --ignore-scripts --save-exact @embedded-postgres/darwin-arm64@17.6.0-beta.15
  (cd .local/node_modules/@embedded-postgres/darwin-arm64 && node scripts/hydrate-symlinks.js)
else
  test -x "$(pg_config --bindir)/initdb" || { echo '请安装 PostgreSQL 17 服务端工具'; exit 1; }
fi
dotnet restore Hegu.MES.sln -m:1 --locked-mode
npm --prefix web ci --no-audit --no-fund
npm --prefix web run build
dotnet build Hegu.MES.sln -m:1 --no-restore --disable-build-servers
