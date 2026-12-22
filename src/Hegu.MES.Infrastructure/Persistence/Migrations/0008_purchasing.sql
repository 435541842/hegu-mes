create table purchase_orders(
  code text primary key, supplier text not null, material text not null references materials(code),
  zone text not null check(zone in ('原料库','冷库','包材库')), qty numeric(18,3) not null check(qty>0),
  price numeric(16,4) check(price>=0), due date not null, need_day date, requester text not null,
  reviewer text, status text not null check(status in ('待审批','已批准','部分到货','已收齐','已驳回','已撤销','已关闭')),
  received numeric(18,3) not null default 0 check(received between 0 and qty),
  revision int not null default 1, created timestamptz not null default now(),
  updated timestamptz not null default now(), check(reviewer is null or reviewer<>requester)
);
create index po_schedule on purchase_orders(material,due) where status in ('待审批','已批准','部分到货');
create index po_lookup on purchase_orders(zone,created desc,code);
create table purchase_history(
  operation text primary key references events(id), po text not null references purchase_orders(code),
  revision int not null, status text not null, lot text unique references lots(code),
  unique(po,revision)
);
create trigger protect_purchase before update or delete on purchase_history for each row execute function preserve_audit();
create trigger keep_purchase before truncate on purchase_history for each statement execute function preserve_audit();

-- Retain the 0005 balance rules and add the new inventory receipt event.
create or replace view lot_movements as
select e.id,e.at,e.lot,e.action,e.batch,e.actor,coalesce(nullif(e.source_device,''),e.device) device,
       e.note,e.qty,
       case when action in ('receive','poReceive','businessRow','replacement','stageWip','review','return','remainder') then qty
            when action in ('issue','supplierReturn') then -qty else 0 end warehouse,
       case when action='issue' then qty
            when action in ('return','feed','sync','correct','reconcile','undoFeed') then -qty else 0 end line,
       case when action in ('feed','sync','correct','reconcile','undoFeed') then qty
            when action='remainder' then -qty else 0 end consumed
from events e
where lot is not null and action in
 ('receive','poReceive','businessRow','replacement','stageWip','supplierReturn','count','review','move','issue','return','feed','sync','correct','reconcile',
  'undoFeed','remainder','handover','reserve','settle','hold','freeze','releaseWip');

-- One statement snapshot. Aggregate each source before joining. Opposite discrepancies
-- on different batches (or separate devices' grants) must never cancel each other.
create or replace function lot_balance(p_lot text)
returns table(lot text, received numeric, recorded numeric, adjusted numeric, issued numeric,
              returned numeric, remainder numeric, consumed numeric, warehouse numeric,
              expected numeric, line numeric, reserved numeric, granted numeric,
              linegap numeric, grantgap numeric, pending text, frozen boolean, supplierreturned numeric)
language sql stable as $balance$
with movements as (
    select m.batch, sum(m.warehouse) expected, sum(m.line) line, sum(m.consumed) consumed,
      sum(m.qty) filter(where action in ('receive','poReceive','businessRow','replacement','stageWip')) recorded,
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
       (select c.id from stock_counts c where c.lot=l.code and c.status='待确认'),l.frozen or upstream_frozen(l.code),t.supplierreturned
from lots l cross join totals t where l.code=p_lot
$balance$;
