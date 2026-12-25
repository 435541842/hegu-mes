#!/usr/bin/env bash
# Local, disposable three-instance lab. No arguments or cluster paths accepted.
set -euo pipefail
source "$(dirname "$0")/env.sh"
umask 077
export PATH="$ROOT/.local/pgtools/dist/bin:$PATH"
server="$ROOT/.local/node_modules/@embedded-postgres/darwin-arm64/native/bin"
if [[ ! -x "$server/initdb" && -x "$ROOT/.local/pgtools/dist/bin/initdb" ]]; then server="$ROOT/.local/pgtools/dist/bin"; fi
if [[ ! -x "$server/initdb" ]]; then server="$(pg_config --bindir)"; fi
for tool in pg_basebackup pg_verifybackup pg_waldump pg_dump pg_restore psql; do "$tool" --version | grep -q ' 17\.' || { echo "需安装 PostgreSQL 17 客户端"; exit 1; }; done
app_dir="$ROOT/src/Hegu.MES.Api"
assembly=bin/Debug/net10.0/Hegu.MES.Api.dll
worker_assembly=../Hegu.MES.Worker/bin/Debug/net10.0/Hegu.MES.Worker.dll
if [[ -n "${MES_RELEASE:-}" ]]; then
  app_dir="$MES_RELEASE"
  assembly=Hegu.MES.Api.dll
  worker_assembly=worker/Hegu.MES.Worker.dll
  (cd "$app_dir"; shasum -a 256 -c SHA256 >/dev/null)
else
  dotnet build Hegu.MES.sln -m:1 --no-restore --disable-build-servers
fi
unset MES_PRINT_QUEUES
lab=$(mktemp -d "$ROOT/.local/drill-XXXXXX")
export MES_LAB="$lab"
echo "隔离演练目录 $lab"
mkdir "$lab/keys" "$lab/archive" "$lab/wal"
unset PGSERVICE PGHOSTADDR PGPASSWORD PGOPTIONS PGDATA
export PGHOST=127.0.0.1 PGPORT=55451 PGUSER=lab PGDATABASE=postgres PGCONNECT_TIMEOUT=3 PGPASSFILE="$lab/pass"
export MES_API_DOCS=0 MES_DEMO=0 MES_TEST=0 MES_LOCAL_NETWORKS=127.0.0.1/32
export MES_PASS_ADMIN=$(openssl rand -hex 18)
pw=$(openssl rand -hex 20)
echo "$pw" > "$lab/pw"
echo "127.0.0.1:*:*:lab:$pw" > "$PGPASSFILE"
export MES_DB="Host=127.0.0.1:55451,127.0.0.1:55452,127.0.0.1:55453;Username=lab;Database=postgres;Password=$pw;Timezone=Asia/Shanghai;Timeout=3;Host Recheck Seconds=1;SSL Mode=Disable"
export MES_KEY_DIR="$lab/keys" MES_KEY_CERT="$lab/tls.pfx" MES_KEY_PASSWORD=$(openssl rand -hex 16)
export ASPNETCORE_Kestrel__Certificates__Default__Path="$MES_KEY_CERT" ASPNETCORE_Kestrel__Certificates__Default__Password="$MES_KEY_PASSWORD"
openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj /CN=localhost -addext subjectAltName=IP:127.0.0.1,DNS:localhost -keyout "$lab/tls.key" -out "$lab/tls.crt" 2>"$lab/cert.log"
openssl pkcs12 -export -inkey "$lab/tls.key" -in "$lab/tls.crt" -out "$MES_KEY_CERT" -passout env:MES_KEY_PASSWORD
one='' two='' denied='' worker=''
export MES_TRANSFER_DIR="$lab/tasks"
cleanup(){
 for pid in "$one" "$two" "$denied" "$worker"; do
   if [[ -n "$pid" ]]; then kill -TERM "$pid" 2>/dev/null || true; wait "$pid" || true; fi
 done
 for id in 1 2 3 4; do
   if [[ -f "$lab/db$id/postmaster.pid" ]]; then "$server/pg_ctl" -D "$lab/db$id" -m fast -w stop || true; fi
 done
}
trap cleanup EXIT
startdb(){
 "$server/pg_ctl" -D "$lab/db$1" -l "$lab/pg$1.log" -o "-h 127.0.0.1 -p 5545$1 -k '' -c timezone=Asia/Shanghai -c wal_keep_size=96MB" -w start
}
sql(){ psql -XAtqw -v ON_ERROR_STOP=1 -p "5545$1" -c "$2"; }
awaitsql(){
 for n in {1..100}; do
  if [[ $(sql "$1" "$2") == t ]]; then return; fi
  sleep 0.1
 done
 echo "未满足数据库条件 $2"; exit 1
}
"$server/initdb" -D "$lab/db1" -U lab --pwfile="$lab/pw" --auth=scram-sha-256 --locale=C -E UTF8 > "$lab/init.log"
cp ops/wal.py "$lab/wal.py"
cat >> "$lab/db1/postgresql.conf" <<'PG'
archive_mode=on
archive_command='python3 ../wal.py archive %p %f ../wal'
PG
startdb 1
for id in 2 3; do
 pg_basebackup -w -d "host=127.0.0.1 port=55451 user=lab application_name=s$id" -D "$lab/db$id" -X stream -c fast
 echo "primary_conninfo='host=127.0.0.1 port=55451 user=lab application_name=s$id'" >> "$lab/db$id/postgresql.auto.conf"
 touch "$lab/db$id/standby.signal"
 startdb "$id"
done
streaming="select count(*)=2 from pg_stat_replication where state='streaming'"
awaitsql 1 "$streaming"
quorum(){
 sql "$1" "alter system set synchronous_standby_names = 'ANY 1 (s2,s3)'"
 sql "$1" "alter system set synchronous_commit='remote_apply'"
 sql "$1" "select pg_reload_conf()" >/dev/null
 awaitsql "$1" "select count(*)>0 from pg_stat_replication where sync_state='quorum' and state='streaming'"
}
quorum 1
service(){
 export MES_LOCAL_PORT="59${1}1" MES_REMOTE_PORT="59${1}2"
 export ASPNETCORE_URLS="https://127.0.0.1:$MES_LOCAL_PORT;https://127.0.0.1:$MES_REMOTE_PORT"
 export Logging__LogLevel__Default=Warning
 (cd "$app_dir"; exec dotnet "$assembly") > "$lab/app$1.log" 2>&1 &
 case "$1" in 1) one=$!;; 2) two=$!;; 3) denied=$!;; esac
}
ready(){
 for n in {1..100}; do
   if curl --max-time 4 -sf --cacert "$lab/tls.crt" "https://127.0.0.1:$1/health/ready" >/dev/null; then return; fi
   sleep 0.15
 done
 tail -16 "$lab"/app*.log; exit 1
}
# Two clean starts must serialize schema changes and leave one entry per version.
migrate() {
 (cd "$app_dir"; MES_LOCAL_PORT=5911 MES_REMOTE_PORT=5912 dotnet "$assembly" --migrate)
}
migrate > "$lab/migrate1.log" 2>&1 & a=$!
migrate > "$lab/migrate2.log" 2>&1 & b=$!
wait "$a" || { tail -8 "$lab/migrate1.log"; exit 1; }
wait "$b" || { tail -8 "$lab/migrate2.log"; exit 1; }
[[ $(sql 1 "select count(*)=56 and max(version)=56 from schema_migrations") == t ]]
echo "并发迁移通过，56 个版本各执行一次"
export MES_METRICS_TOKEN="$(openssl rand -hex 24)"
if [[ "${BULK_LOAD:-0}" != 1 ]]; then export MES_PILOT_LINE=1; fi
MES_API_DOCS=1 service 1
ready 5911
metric_probe(){
 printf 'header = "Authorization: Bearer %s"\n' "$1" | curl --config - --max-time 5 --cacert "$lab/tls.crt" -sS -o /dev/null -w '%{http_code}' "https://127.0.0.1:$2/metrics"
}
[[ $(metric_probe invalid 5911) == 401 ]]
[[ $(metric_probe "$MES_METRICS_TOKEN" 5911) == 200 ]]
[[ $(metric_probe "$MES_METRICS_TOKEN" 5912) == 403 ]]
echo "监控令牌与厂内外隔离通过"
service 2
ready 5921
[[ $(curl -sS --cacert "$lab/tls.crt" -o /dev/null -w '%{http_code}' https://127.0.0.1:5921/openapi/v1.json) == 404 ]]
CURL_CA_BUNDLE="$lab/tls.crt" bash ops/check-entry.sh https://127.0.0.1:5911 https://127.0.0.1:5912
kill -0 "$one"; kill -0 "$two"
MES_LOCAL_NETWORKS=192.0.2.0/24 service 3
ready 5932
kill -0 "$denied"
[[ $(curl -sS --cacert "$lab/tls.crt" -o /dev/null -w '%{http_code}' https://127.0.0.1:5931/api/v1/session) == 403 ]]
kill -TERM "$denied"; wait "$denied"; denied=''
echo "厂内端口的非许可来源已拒绝"
export NODE_EXTRA_CA_CERTS="$lab/tls.crt"
if [[ "${SHIFT_REPLAY:-0}" == 1 ]]; then
  [[ -z "${SOAK_SECONDS:-}" ]] || { echo '请选择连续运行或加速回放其中一项'; exit 2; }
  export SOAK_SECONDS=720
fi
if [[ -n "${SOAK_SECONDS:-}" && ! "$SOAK_SECONDS" =~ ^[1-9][0-9]{0,4}$ ]]; then exit 2; fi
if [[ "${BULK_LOAD:-0}" == 1 ]]; then
 export MES_READ_DB="Host=127.0.0.1;Port=55453;Username=lab;Database=postgres;Password=$pw;Timezone=Asia/Shanghai;Timeout=5;SSL Mode=Disable"
 start_worker(){
   (cd "$app_dir"; exec dotnet "$worker_assembly") >>"$lab/worker.log" 2>&1 &
   worker=$!
 }
 start_worker
 python3 tests/bulk.py prepare
 for i in {0..49}; do
   sql 1 "insert into events(id,action,actor,device,at,note) select 'H-'||g,'partner','lab','D01','2020-01-01 00:00+08'::timestamptz+g*interval '1 second','历史记录' from generate_series($i*100000+1,($i+1)*100000) g"
   if ((i%10==9)); then echo "seeded $(( (i+1)*100000 ))"; fi
 done
 sql 1 "analyze events"
 node tests/bulk.mjs queue
 for n in {1..250}; do
   if [[ $(sql 1 "select exists(select 1 from transfers where status='处理中' and done>0 and kind='业务导入')") == t ]]; then break; fi
   sleep 0.1
 done
 kill -KILL "$worker"; wait "$worker" || true; worker=''
 start_worker
 node tests/bulk.mjs run
 python3 tests/bulk.py verify
 [[ $(sql 1 "select count(*)=500000 from orders where code like 'PERF-%'") == t ]]
 [[ $(sql 1 "select count(*)=500000 from events where action='businessRow'") == t ]]
 scans=$(cat "$lab/scans.txt")
 [[ "$scans" =~ ^[1-9][0-9]*$ ]]
 [[ $(sql 1 "select count(*)=$scans and sum(qty)=$scans and count(distinct (batch,source_device))=60 from events where action='feed' and lot='MIX-LOT'") == t ]]
 [[ $(sql 1 "select count(*)=60 and bool_and(qty=1000-$scans/60 and reserved=0) from allocations where lot='MIX-LOT'") == t ]]
 echo "Verified $scans scans, 60 per-device allocation balances and audit rows"
 echo 'Bulk commit and audit counts verified'
 exit 0
fi
[[ $(curl -sS --cacert "$lab/tls.crt" -o /dev/null -w '%{http_code}' https://127.0.0.1:5911/health/worker) == 503 ]]
node tests/drill.mjs alert
(cd "$app_dir"; exec dotnet "$worker_assembly") >>"$lab/worker.log" 2>&1 &
worker=$!
awaitsql 1 "select exists(select 1 from worker_pulse where version='7.6.0')"
CURL_CA_BUNDLE="$lab/tls.crt" MES_CHECK_WORKER=1 bash ops/check-entry.sh https://127.0.0.1:5911 https://127.0.0.1:5912
CURL_CA_BUNDLE="$lab/tls.crt" bash ops/check-pilot.sh 1 https://127.0.0.1:5911 https://127.0.0.1:5912 https://127.0.0.1:5921 https://127.0.0.1:5922
if CURL_CA_BUNDLE="$lab/tls.crt" MES_EXPECT_PILOT_LINE=2 bash ops/check-entry.sh https://127.0.0.1:5911 https://127.0.0.1:5912 > "$lab/wrong-line.log" 2>&1; then exit 1; fi
grep -q '入口试点范围不符' "$lab/wrong-line.log"
node tests/drill.mjs launch
# A disposable loopback cluster has no production DB TLS, printers or off-site DR.
if (cd "$app_dir"; dotnet "$assembly" --pilot-check) > "$lab/inspect.json"; then exit 1; else [[ $? == 2 ]];fi
python3 -B - "$lab/inspect.json" <<'PY'
import json,sys
data=json.load(open(sys.argv[1]))
assert not data['passed'] and data['line']==1
assert all(data['checks'][k] for k in ['database','entry','schema','replicas','admins','catalog','factory','line','tls','keyring'])
assert {'recovery','databaseTls','printerRoutes','terminal'} <= set(data['failed'])
print('生产预检正确拦截未接入的打印机、终端、容灾和数据库 TLS')
PY
awaitsql 1 "select count(*)=1 from auto_runs where code='HA47' and state='已完成'"
kill -TERM "$worker"; wait "$worker" || true; worker=''
# Remove the deployment limit only inside this disposable lab, after full approval.
kill -TERM "$one" "$two"
wait "$one" || true; wait "$two" || true; one=''; two=''
unset MES_PILOT_LINE
MES_API_DOCS=1 service 1
service 2
ready 5911
ready 5921
CURL_CA_BUNDLE="$lab/tls.crt" MES_EXPECT_PILOT_LINE=0 bash ops/check-entry.sh https://127.0.0.1:5921 https://127.0.0.1:5922
node tests/drill.mjs queue
node tests/drill.mjs load
source "$ROOT/tests/replica-exports.sh"
if [[ -n "${SOAK_SECONDS:-}" ]]; then
  [[ $(sql 1 "select count(*)=30 and bool_and(n=$SOAK_SECONDS) from (select batch,source_device,count(*) n from events where action='feed' and lot='ENDURANCE' group by batch,source_device) grouped") == t ]]
  echo "持续负载每个批次工位扣料笔数均通过数据库复核"
fi
if [[ "${BROWSER_TEST:-0}" == 1 ]]; then node web/remote.mjs; fi
# Failover test with positive fencing. Never promote on a network timeout alone.
kill -TERM "$one"; wait "$one"; one=''
node tests/drill.mjs standby
"$server/pg_ctl" -D "$lab/db1" -m fast -w stop
[[ ! -f "$lab/db1/postmaster.pid" ]]
if "$server/pg_ctl" -D "$lab/db1" status >/dev/null; then exit 1; fi
[[ $(curl -sS --max-time 6 --cacert "$lab/tls.crt" -o /dev/null -w '%{http_code}' https://127.0.0.1:5921/health/ready) == 503 ]]
curl -fsS --cacert "$lab/tls.crt" https://127.0.0.1:5921/health/live >/dev/null
echo "无可写主库时进程存活，就绪探针返回 503"
for id in 2 3; do
 awaitsql "$id" "select pg_is_in_recovery() and pg_last_wal_replay_lsn()>=pg_last_wal_receive_lsn()"
done
a=$(sql 2 'select pg_last_wal_replay_lsn()')
b=$(sql 3 'select pg_last_wal_replay_lsn()')
primary=2; replica=3
if [[ $(sql 2 "select '$b'::pg_lsn > '$a'::pg_lsn") == t ]]; then primary=3; replica=2; fi
"$server/pg_ctl" -D "$lab/db$primary" -w promote
echo "primary_conninfo='host=127.0.0.1 port=5545$primary user=lab application_name=s$replica'" >> "$lab/db$replica/postgresql.auto.conf"
"$server/pg_ctl" -D "$lab/db$replica" reload
awaitsql "$primary" "select count(*)=1 from pg_stat_replication where state='streaming'"
quorum "$primary"
export PGPORT="5545$primary"
ready 5921
# Resume a queued action on the promoted database without re-delivering its sibling.
(cd "$app_dir"; exec dotnet "$worker_assembly") >>"$lab/worker.log" 2>&1 &
worker=$!
awaitsql "$primary" "select count(*)=2 from auto_runs where code='HA47' and state='已完成'"
kill -TERM "$worker"; wait "$worker" || true; worker=''
node tests/drill.mjs promoted
# Rejoin the original node from a fresh base backup, keeping its old data intact.
mv "$lab/db1" "$lab/fenced"
pg_basebackup -w -D "$lab/db1" -X stream -c fast
echo "primary_conninfo='host=127.0.0.1 port=$PGPORT user=lab application_name=s1'" >> "$lab/db1/postgresql.auto.conf"
touch "$lab/db1/standby.signal"
startdb 1
awaitsql "$primary" "$streaming"
sql "$primary" "alter system set synchronous_standby_names='ANY 1 (s1,s$replica)'"
sql "$primary" 'select pg_reload_conf()' >/dev/null
awaitsql "$primary" "select count(*)=2 from pg_stat_replication where state='streaming' and sync_state='quorum'"
echo "新主 ${PGPORT}，已恢复一主两备"
# Quiesce the last test API, including its incident scanner. The snapshot, restore
# and recovery-point checks must compare the same data, including alert evidence.
kill -TERM "$two"; wait "$two"; two=''
export MES_BACKUP_DIR="$lab/archive"
archive=$(bash ops/backup.sh)
target=$(bash ops/restore-check.sh "$archive")
digest(){
 psql -XAtqw -v ON_ERROR_STOP=1 -d "$1" <<'SQL'
select format('select %L,count(*),md5(string_agg(md5(row_to_json(t)::text),'''' order by md5(row_to_json(t)::text))) from %I.%I t;',schemaname||'.'||tablename,schemaname,tablename)
 from pg_tables where schemaname in(select space from public.group_nodes) order by schemaname,tablename \gexec
SQL
}
digest postgres > "$lab/expected"
digest "$target" > "$lab/actual"
diff -u "$lab/expected" "$lab/actual"
# Independent business manifest, read-only on both databases.
python3 -B ops/preflight.py capture "$lab/baseline.json"
PGDATABASE="$target" python3 -B ops/preflight.py verify "$lab/baseline.json"
sed 's/"rows": [0-9]*/"rows": -1/' "$lab/baseline.json" > "$lab/invalid.json"
if PGDATABASE="$target" python3 -B ops/preflight.py verify "$lab/invalid.json" 2>"$lab/mismatch.log"; then
  echo '核账未识别被改动的清单'; exit 1
else
  [[ $? == 1 ]] && grep -q 'lots' "$lab/mismatch.log" || exit 1
fi
echo '核账拒绝错误基线'
mkdir "$lab/damaged"
cp "$archive/SHA256" "$lab/damaged/"
head -c 256 "$archive/mes.dump" > "$lab/damaged/mes.dump"
if bash ops/restore-check.sh "$lab/damaged" > "$lab/negative.log" 2>&1; then exit 1; fi
echo "全表恢复一致，损坏备份被拒绝"
# Isolated point-in-time recovery. db4 is always a new, verified copy in this lab.
MES_DR_FAST_CHECKPOINT=1 python3 -B ops/wal.py base "$lab/base"
before=$(sql "$primary" "select offline_minutes from settings where id=1")
sql "$primary" "select pg_create_restore_point('before_setting_change')" >/dev/null
timestamp=$(sql "$primary" "select clock_timestamp()")
sql "$primary" "update settings set offline_minutes=31 where id=1"
[[ $(sql "$primary" "select offline_minutes from settings where id=1") == 31 ]]
segment=$(sql "$primary" 'select pg_walfile_name(pg_current_wal_lsn())')
sql "$primary" 'select pg_switch_wal()' >/dev/null
awaitsql "$primary" "select last_archived_wal >= '$segment' from pg_stat_archiver"
cmp "$lab/db$primary/pg_wal/$segment" "$lab/wal/$segment"
# Verify both operators' choices on separate copies. No automatic promotion.
for kind in name time; do
 if [[ "$kind" == name ]];then
   python3 -B ops/continuity.py stage-pitr "$lab/base" "$lab/db4" --name before_setting_change
 else
   python3 -B ops/continuity.py stage-pitr "$lab/base" "$lab/db4" --time "$timestamp"
 fi
 startdb 4
 awaitsql 4 "select pg_is_in_recovery() and pg_get_wal_replay_pause_state()='paused'"
 [[ $(sql 4 "select offline_minutes from settings where id=1") == 30 ]]
 sql 4 'select pg_wal_replay_resume()' >/dev/null
 awaitsql 4 'select not pg_is_in_recovery()'
 PGPORT=55454 digest postgres > "$lab/recovered"
 diff -u "$lab/expected" "$lab/recovered"
 if [[ "$kind" == name ]];then
   "$server/pg_ctl" -D "$lab/db4" -m fast -w stop
   mv "$lab/db4" "$lab/named"
 fi
done
[[ $before == 30 && $(sql 4 "select offline_minutes from settings where id=1") == "$before" ]]
PGPORT=55454 digest postgres > "$lab/recovered"
diff -u "$lab/expected" "$lab/recovered"
echo "WAL 命名恢复点和指定时间恢复验证通过：误改后 31 分钟，恢复库 30 分钟，全部业务表摘要一致"
