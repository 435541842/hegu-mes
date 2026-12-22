-- Event rows and stock updates already commit in the same transaction. Derive the
-- two sides of each movement without posting a second copy on retries.
create index events_lot_cursor on events(lot,at desc,id desc) where lot is not null;

create view lot_movements as
select e.id,e.at,e.lot,e.action,e.batch,e.actor,coalesce(nullif(e.source_device,''),e.device) device,
       e.note,e.qty,
       case when action in ('receive','businessRow','review','return','remainder') then qty
            when action='issue' then -qty else 0 end warehouse,
       case when action='issue' then qty
            when action in ('return','feed','sync','correct','reconcile','undoFeed') then -qty else 0 end line,
       case when action in ('feed','sync','correct','reconcile','undoFeed') then qty
            when action='remainder' then -qty else 0 end consumed
from events e
where lot is not null and action in
 ('receive','businessRow','count','review','move','issue','return','feed','sync','correct','reconcile',
  'undoFeed','remainder','handover','reserve','settle','hold','freeze');

-- One statement snapshot. Aggregate each source before joining. Opposite discrepancies
-- on different batches (or separate devices' grants) must never cancel each other.
create function lot_balance(p_lot text)
returns table(lot text, received numeric, recorded numeric, adjusted numeric, issued numeric,
              returned numeric, remainder numeric, consumed numeric, warehouse numeric,
              expected numeric, line numeric, reserved numeric, granted numeric,
              linegap numeric, grantgap numeric, pending text, frozen boolean)
language sql stable as $balance$
with movements as (
    select m.batch, sum(m.warehouse) expected, sum(m.line) line, sum(m.consumed) consumed,
      sum(m.qty) filter(where action in ('receive','businessRow')) recorded,
      sum(m.qty) filter(where action='review') adjusted,
      sum(m.qty) filter(where action='issue') issued,
      sum(m.qty) filter(where action='return') returned,
      sum(m.qty) filter(where action='remainder') remainder
    from lot_movements m where m.lot=p_lot group by m.batch
), balances as (
    select a.batch,sum(a.qty) line,sum(a.reserved) reserved,sum(coalesce(g.qty,0)) granted,
      sum(abs(a.reserved-coalesce(g.qty,0))) grantgap
    from allocations a left join grants g on g.allocation=a.id and g.active
    where a.lot=p_lot group by a.batch
), totals as (
    select coalesce(sum(m.recorded),0) recorded,coalesce(sum(m.adjusted),0) adjusted,
      coalesce(sum(m.issued),0) issued,coalesce(sum(m.returned),0) returned,
      coalesce(sum(m.remainder),0) remainder,coalesce(sum(m.consumed),0) consumed,
      coalesce(sum(m.expected),0) expected,coalesce(sum(b.line),0) line,
      coalesce(sum(b.reserved),0) reserved,coalesce(sum(b.granted),0) granted,
      coalesce(sum(abs(coalesce(m.line,0)-coalesce(b.line,0))),0) linegap,
      coalesce(sum(b.grantgap),0) grantgap
    from movements m full join balances b using(batch)
)
select l.code,l.received,t.recorded,t.adjusted,t.issued,t.returned,t.remainder,t.consumed,l.qty,
       t.expected,t.line,t.reserved,t.granted,t.linegap,t.grantgap,
       (select c.id from stock_counts c where c.lot=l.code and c.status='待确认'),l.frozen
from lots l cross join totals t where l.code=p_lot
$balance$;
