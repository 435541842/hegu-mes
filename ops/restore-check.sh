#!/usr/bin/env bash
# Run on an isolated restore host. Never replace, truncate or drop a database.
set -euo pipefail
umask 077
cd "${1:?请提供可信备份目录}"
[[ -f SHA256 && -f mes.dump ]] || exit 1
grep -Eq '^[0-9a-f]{64}  mes\.dump$' SHA256 && [[ $(wc -l < SHA256) -eq 1 ]] || exit 1
if command -v sha256sum >/dev/null; then sha256sum -c SHA256 >&2; else shasum -a 256 -c SHA256 >&2; fi
target="mes_restore_$(date -u +%Y%m%d%H%M%S)_$(openssl rand -hex 4)"
psql -Xqw -v ON_ERROR_STOP=1 -d postgres -c "CREATE DATABASE $target TEMPLATE template0"
echo "演练库 $target" >&2
# template0 already includes public. Select its contents without creating it again.
pg_restore --list mes.dump | awk '!/ SCHEMA - public / && !/ COMMENT - SCHEMA public /' |
  pg_restore -w --use-list=/dev/stdin --exit-on-error --single-transaction --no-owner --no-privileges --dbname="$target" mes.dump
psql -Xqw -d "$target" -v ON_ERROR_STOP=1 >&2 <<'SQL'
do $restore$
declare p record; valid boolean;
begin
  if to_regclass('public.group_nodes') is not null then
    for p in select code,space from public.group_nodes where space is not null loop
      if p.space<>'public' and p.space !~ '^plant_[a-f0-9]{32}$' then raise exception '工厂数据空间错误'; end if;
      execute format('select exists(select 1 from %1$I.group_identity where site=$1 and hub=''public'')
         and not exists(select 1 from %1$I.allocations a where reserved <>
            (select coalesce(sum(qty),0) from %1$I.grants g where active and allocation=a.id))
         and not exists(select 1 from %1$I.batches b where shipped <>
            (select coalesce(sum(qty),0) from %1$I.shipments s where s.batch=b.code))',p.space)
        into valid using p.code;
      if valid is distinct from true then raise exception '恢复工厂 % 核对失败',p.code;end if;
    end loop;
  end if;
  if not exists(select 1 from public.settings where id=1)
     or exists(select 1 from public.allocations a where reserved <>
        (select coalesce(sum(qty),0) from public.grants g where active and allocation=a.id))
     or exists(select 1 from public.batches b where shipped <>
        (select coalesce(sum(qty),0) from public.shipments s where s.batch=b.code))
  then raise exception '恢复库业务核对失败'; end if;
  if to_regclass('public.recalls') is not null then
    if exists(select 1 from public.recalls r where
       r.revision<>(select count(*) from public.recall_history h where h.recall=r.id)
       or (r.status='已结案' and r.isolated_at is null)
       or (r.status<>'已排除' and exists(
          select 1 from public.shipments s left join public.recall_shipments x
          on x.shipment=s.id and x.recall=r.id
          where s.batch=r.batch and (x.shipment is null or x.recovered+x.disposed>s.qty
          or (r.status='已结案' and (x.notified_at is null or x.recovered+x.disposed<>s.qty))))))
    then raise exception '恢复库召回记录核对失败'; end if;
  end if;
end $restore$;
select (select count(*) from public.orders) as orders,(select count(*) from public.batches) as batches,
   (select count(*) from public.lots) as lots,(select count(*) from public.events) as events,
   (select count(*) from public.inspections where photo is not null) as photos;
SQL
echo "$target"
