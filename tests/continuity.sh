#!/usr/bin/env bash
# Solely the disposable TLS login fixture. Test real protected keys, signed snapshots and attached files.
set -euo pipefail
source scripts/env.sh
lab="$IDENTITY_LAB"
[[ "$PGPORT" = 55448 && "$lab" = "$ROOT"/.local/identity-* && "$PGHOST" = 127.0.0.1 ]]
[[ "$(psql -XAtqw -c 'show cluster_name')" = mes-recovery ]]
export MES_DR_MIRROR="$lab/remote" MES_BACKUP_DIR="$lab/backup" MES_DR_SECRET_FILE="$lab/manifest.key"
export MES_DR_USER="$PGUSER" MES_DR_PORT="$PGPORT" MES_DR_PASSFILE="$lab/pass"
export MES_DR_API="$ROOT/src/Hegu.MES.Api/bin/Debug/net10.0/Hegu.MES.Api.dll"
mkdir "$lab/recovered" "$MES_DR_MIRROR" "$MES_BACKUP_DIR"
openssl rand -out "$MES_DR_SECRET_FILE" 48
echo "127.0.0.1:*:*:lab:$PGPASSWORD" > "$MES_DR_PASSFILE"
file=00000000000000000000000000000001.upload
echo "MES-69" > "$MES_TRANSFER_DIR/$file"
hash=$(shasum -a 256 "$MES_TRANSFER_DIR/$file"|awk '{print $1}')
psql -Xqw -v ON_ERROR_STOP=1 -v digest="$hash" -v file="$file" <<'SQL'
insert into lines(id,name) values(690,'演练线');
insert into materials(code,name,unit,kind,days) values('M','测试物料','袋','主料',365);
insert into lots(code,material,supplier,made,expires,received,qty,zone)
  values('LOAD','M','测试',current_date,current_date+365,10,0,'原料库');
insert into products(code,name,bom) values('P','演练',array['M']);
insert into orders(code,line,product,plan) values('O',690,'P',100);
insert into batches(code,wo,version,bom,rules,config) values('B','O',1,array['M'],'{}','{}');
insert into allocations(id,batch,lot,device,qty,reserved) values('A','B','LOAD','D01',10,3);
insert into grants(id,allocation,qty,expires) values('G','A',3,now()+interval '30 minutes');
insert into transfers(id,actor,role_key,actor_version,full_name,kind,format,stage,digest,source)
 values(gen_random_uuid(),'admin','admin','1','演练','业务导入','xlsx','预检',:'digest',:'file');
SQL
remote=$(python3 -B ops/continuity.py snapshot)
python3 -B ops/continuity.py verify "$remote"
python3 -B ops/continuity.py drill "$lab/recovered" > "$lab/verified"
cat "$lab/verified"
db=$(tail -1 "$lab/verified")
cmp "$MES_TRANSFER_DIR/$file" "$lab/recovered/$db/MAIN/tasks/$file"
[[ $(psql -XAtqw -d "$db" -c "select blocked and active and g.qty=3 and reserved=3 from grants g join allocations a on g.allocation=a.id where g.id='G'") == t ]]
[[ $(psql -XAtqw -d "$db" -c 'select count(*) from access_sessions where ended is null') == 0 ]]
[[ $(psql -XAtqw -c "select blocked from grants where id='G'") == f ]]
[[ $(psql -XAtqw -c "select count(*) from access_sessions where ended is null") -gt 0 ]]
echo "corrupt" >> "$remote/MAIN/tasks/$file"
if python3 -B ops/continuity.py drill "$lab/recovered" >"$lab/negative" 2>&1;then exit 1;fi
[[ $(psql -XAtqw -c "select count(*) from pg_database where datname like 'mes_restore_%'") == 1 ]]
cp "$MES_TRANSFER_DIR/$file" "$remote/MAIN/tasks/$file"
python3 -B ops/continuity.py verify "$remote"
echo 'Isolated key, attachment, session fencing, reservation, tamper refusal passed'
