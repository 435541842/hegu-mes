#!/usr/bin/env bash
set -eu
source "$(dirname "$0")/env.sh"
pid=$(cat ".local/server-${PORT:-5280}.pid")
[[ "$pid" =~ ^[0-9]+$ ]] || exit 1
if [[ "$(ps -p "$pid" -o command=)" != *"dotnet bin/Debug/net10.0/Hegu.MES.Api.dll"* ]]; then
 echo '没有找到对应的本机 MES 服务，未停止任何进程。'
 exit 1
fi
if [[ "$(lsof -a -d cwd -p "$pid" -Fn | grep '^n')" != "n$ROOT/src/Hegu.MES.Api" ]]; then
 echo '服务目录不符，未停止任何进程。'
 exit 1
fi
kill -TERM "$pid"
for i in {1..50}; do
  if ! kill -0 "$pid" 2>/dev/null; then exit 0; fi
  sleep 0.2
done
exit 1
