-- Quantity and actor live in the immutable event. Keep business document references
-- separate from the operation id so that re-entering the same slip cannot debit twice.
create table supplier_returns(
 id text primary key references events(id),
 lot text not null references lots(code), zone text not null,
 mode text not null check(mode in ('退货','换货')),
 slip text not null, unique(lot,slip)
);
create table replacements(
 id text primary key references events(id),
 return_id text not null references supplier_returns(id),
 lot text not null unique references lots(code),
 slip text not null, unique(return_id,slip)
);
create trigger protect_returns before update or delete on supplier_returns for each row execute function preserve_audit();
create trigger keep_returns before truncate on supplier_returns for each statement execute function preserve_audit();
create trigger protect_replacements before update or delete on replacements for each row execute function preserve_audit();
create trigger keep_replacements before truncate on replacements for each statement execute function preserve_audit();

create view supplier_return_history as
select r.*,l.material,l.supplier,m.name,m.unit,e.at,e.actor,e.note,e.qty,
       s.arrived,case when r.mode='换货' then e.qty-s.arrived else 0 end remaining
from supplier_returns r join events e on e.id=r.id
join lots l on l.code=r.lot join materials m on m.code=l.material
cross join lateral (
    select coalesce(sum(a.qty),0) arrived from replacements p join events a on a.id=p.id
    where p.return_id=r.id
) s;

create or replace view lot_movements as
select e.id,e.at,e.lot,e.action,e.batch,e.actor,coalesce(nullif(e.source_device,''),e.device) device,
       e.note,e.qty,
       case when action in ('receive','businessRow','replacement','review','return','remainder') then qty
            when action in ('issue','supplierReturn') then -qty else 0 end warehouse,
       case when action='issue' then qty
            when action in ('return','feed','sync','correct','reconcile','undoFeed') then -qty else 0 end line,
       case when action in ('feed','sync','correct','reconcile','undoFeed') then qty
            when action='remainder' then -qty else 0 end consumed
from events e
where lot is not null and action in
 ('receive','businessRow','replacement','supplierReturn','count','review','move','issue','return','feed','sync','correct','reconcile',
  'undoFeed','remainder','handover','reserve','settle','hold','freeze');

-- One statement snapshot. Aggregate each source before joining. Opposite discrepancies
-- on different batches (or separate devices' grants) must never cancel each other.
drop function lot_balance(text);
create function lot_balance(p_lot text)
returns table(lot text, received numeric, recorded numeric, adjusted numeric, issued numeric,
              returned numeric, remainder numeric, consumed numeric, warehouse numeric,
              expected numeric, line numeric, reserved numeric, granted numeric,
              linegap numeric, grantgap numeric, pending text, frozen boolean, supplierreturned numeric)
language sql stable as $balance$
with movements as (
    select m.batch, sum(m.warehouse) expected, sum(m.line) line, sum(m.consumed) consumed,
      sum(m.qty) filter(where action in ('receive','businessRow','replacement')) recorded,
      sum(m.qty) filter(where action='review') adjusted,
      sum(m.qty) filter(where action='supplierReturn') supplierreturned,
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
    select coalesce(sum(m.recorded),0) recorded,coalesce(sum(m.supplierreturned),0) supplierreturned,
      coalesce(sum(m.adjusted),0) adjusted,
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
       (select c.id from stock_counts c where c.lot=l.code and c.status='待确认'),l.frozen,t.supplierreturned
from lots l cross join totals t where l.code=p_lot
$balance$;
