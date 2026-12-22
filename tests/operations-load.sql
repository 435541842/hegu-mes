\set ON_ERROR_STOP on
-- Only temporary tables can be resolved by this transaction.
begin;
set local search_path = pg_temp;
set local jit = off;
create temp table printjobs as
select now()-n*interval '1 second' as "at", case when n%1000=0 then '待核实' else '完成' end state
from generate_series(1,500000) n;
create temp table purchase_orders as
select current_date-n%100 due, case when n%2000=0 then '部分到货' else '已关闭' end status
from generate_series(1,500000) n;
update purchase_orders set due=current_date-1 where status='部分到货';
create temp table mdm_requests as select n id,'actor'||n%1000 actor from generate_series(1,300000) n;
create temp table mdm_decisions as select n id, now()-n*interval '1 hour' decided from generate_series(1,300000) n;
alter table mdm_requests add primary key(id);
alter table mdm_decisions add primary key(id);
analyze printjobs;
analyze purchase_orders;
analyze mdm_requests;
analyze mdm_decisions;
create temp view ops_sample as select
  (select count(*) from printjobs where state in ('待恢复','待核实')) jobs,
  (select count(*) from purchase_orders where status in ('已批准','部分到货') and due<current_date) late,
  (select count(*) from mdm_requests r join mdm_decisions d using(id)
    where r.actor='actor1' and d.decided>=now()-interval '30 days') approved;
create function pg_temp.profile(phase text) returns void language plpgsql as $$
declare stats json; elapsed numeric[]='{}'; result record;
begin
  select * into result from ops_sample;
  if (result.jobs,result.late,result.approved)<>(500::bigint,250::bigint,1::bigint) then raise exception 'bad counts %',result; end if;
  for n in 1..5 loop
    execute 'explain (analyze,buffers,format json) select * from ops_sample' into stats;
    elapsed=array_append(elapsed,(stats->0->>'Execution Time')::numeric);
  end loop;
  raise notice '% ms % median %',phase,elapsed,(select percentile_disc(0.5) within group(order by t) from unnest(elapsed) t);
  if phase='after' and (stats::text not like '%ops_print_attention%' or stats::text not like '%ops_po_outstanding%'
      or stats::text not like '%mdm_my_requests%' or stats::text not like '%mdm_recent_results%') then
    raise exception 'expected index missing %',stats;
  end if;
end $$;
select pg_temp.profile('before');
\ir ../src/Hegu.MES.Infrastructure/Persistence/Migrations/0038_operations.sql
select pg_temp.profile('after');
explain (analyze,buffers) select * from ops_sample;
rollback;
