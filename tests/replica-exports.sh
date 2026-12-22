# Invoked only from scripts/drill.sh, with a new test cluster and the two fixture factories.
[[ "$lab" == "$ROOT"/.local/drill-* && "$PGPORT" == 55451 && "$PGUSER" == lab ]]
plant=$(sql 1 "select space from group_nodes where code='PLANT35'")
[[ "$plant" =~ ^plant_[0-9a-f]{32}$ ]]
(
 export MES_FACTORY_CODE=PLANT35 MES_TRANSFER_DIR="$lab/branch-tasks"
 migrate
)
sql 1 "insert into events(id,actor,action,device,note,at) values('same-event','admin','partner','D01','MAIN-ONLY','2019-03-01 12:00:00+08');
 set search_path=$plant;
 insert into events(id,actor,action,device,note,at) values('same-event','admin','partner','D01','BRANCH-ONLY','2019-03-01 12:00:00+08');
 insert into transfers(id,actor,role_key,actor_version,full_name,kind,format,params,stage)
 select gen_random_uuid(),login,role_key,revision::text,full_name,'操作流水','csv',
 jsonb_build_object('from','2019-03-01','to','2019-03-01'),'导出' from users where login='admin';"
(
 cd "$app_dir"
 export MES_FACTORY_CODE=PLANT35 MES_TRANSFER_DIR="$lab/branch-tasks"
 # Deliberately leave the reader on its default search path.
 export MES_READ_DB="Host=127.0.0.1;Port=55453;Username=lab;Database=postgres;Password=$pw;Timezone=Asia/Shanghai;Timeout=5;SSL Mode=Disable"
 exec dotnet "$worker_assembly"
) >"$lab/branch-worker.log" 2>&1 &
worker=$!
awaitsql 1 "select count(*)=1 from $plant.transfers where status='已完成' and total=1"
file=$(sql 1 "select artifact from $plant.transfers where status='已完成'")
[[ "$file" =~ ^[a-f0-9]{32}\.zip$ ]]
python3 - "$lab/branch-tasks/$file" <<'PY'
import sys,zipfile
with zipfile.ZipFile(sys.argv[1]) as z:
    data=z.read("MES-001.csv").decode("utf-8-sig")
    assert 'BRANCH-ONLY' in data and 'MAIN-ONLY' not in data
PY
kill -TERM "$worker"; wait "$worker" || true; worker=''
echo "Physical replica export passed: same event ID, default reader path, branch rows only"

