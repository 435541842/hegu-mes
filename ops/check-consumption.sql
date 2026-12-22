-- Run on a restored 0040 or 0041 database. Explicitly set plant to the factory schema.
-- Report the affected output and the source process with missing consumption.
\set ON_ERROR_STOP on
begin transaction isolation level repeatable read read only;
set local statement_timeout = '90s';
set local search_path to :"plant";
with missing as materialized (
  select b.code, x.material, u.gross, u.returned, u.net, u.standard
  from batches b left join lateral unnest(b.bom) x(material) on true
  left join batch_usage u on u.batch=b.code and u.material=x.material
  where coalesce(u.net,0)<=0
), impacted as (
  select code as batch, code as source from missing
  union
  select i.batch, w.batch from missing m join wip_lots w on w.batch=m.code
  join active_inputs i on i.lot=w.lot
  union
  select i.batch, w.batch from missing m join wip_lots w on w.batch=m.code
  join wip_ancestors a on a.ancestor=w.lot join active_inputs i on i.lot=a.lot
)
select b.code as batch, b.wo, b.product, b.state, b.qty as production, b.shipped,
       m.code as source_batch, m.material, m.gross, m.returned, m.net, m.standard
from impacted i join batches b on b.code=i.batch join missing m on m.code=i.source
where b.qty>0 and (b.closed is not null or b.state in ('已结批','待放行','已放行'))
order by b.shipped desc,b.code,m.code,m.material;
rollback;
