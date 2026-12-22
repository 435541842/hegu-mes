-- One closed process batch produces one isolated inventory lot.
create table wip_lots(
 batch text primary key references batches(code),
 lot text not null unique references lots(code),
 operation text not null unique references events(id)
);
-- Snapshot all distinct ancestors at close-out. Direct inputs continue to come
-- from active_inputs. An upstream batch cannot change after stock is posted.
create table wip_ancestors(
 lot text not null references wip_lots(lot),
 ancestor text not null references lots(code), check(ancestor<>lot),
 primary key(lot,ancestor)
);
create index wip_descendants on wip_ancestors(ancestor,lot);
create trigger protect_wip before update or delete on wip_lots for each row execute function preserve_audit();
create trigger protect_ancestry before update or delete on wip_ancestors for each row execute function preserve_audit();
create trigger keep_wip before truncate on wip_lots for each statement execute function preserve_audit();
create trigger keep_ancestry before truncate on wip_ancestors for each statement execute function preserve_audit();

create function upstream_frozen(input_lot text) returns boolean language sql stable as $$
 select exists(select 1 from wip_ancestors a join lots l on l.code=a.ancestor
               where a.lot=input_lot and l.frozen)
$$;

create function input_tree(process_batch text) returns table(lot text) language sql stable as $$
 with used as (select distinct i.lot from active_inputs i where i.batch=process_batch)
 select u.lot from used u
 union select a.ancestor from used u join wip_ancestors a on a.lot=u.lot
$$;

create or replace function first_stock(mat text,policy text) returns text language sql stable as $first$
  select case when policy='FIFO' then
    (select code from lots where material=mat and qty>0 and not frozen and not upstream_frozen(code) and expires>=current_date
      order by received_at nulls first,expires,code limit 1)
  else
    (select code from lots where material=mat and qty>0 and not frozen and not upstream_frozen(code) and expires>=current_date
      order by expires,received_at nulls first,code limit 1)
  end
$first$;

create or replace view lot_movements as
select e.id,e.at,e.lot,e.action,e.batch,e.actor,coalesce(nullif(e.source_device,''),e.device) device,
       e.note,e.qty,
       case when action in ('receive','businessRow','replacement','stageWip','review','return','remainder') then qty
            when action in ('issue','supplierReturn') then -qty else 0 end warehouse,
       case when action='issue' then qty
            when action in ('return','feed','sync','correct','reconcile','undoFeed') then -qty else 0 end line,
       case when action in ('feed','sync','correct','reconcile','undoFeed') then qty
            when action='remainder' then -qty else 0 end consumed
from events e
where lot is not null and action in
 ('receive','businessRow','replacement','stageWip','supplierReturn','count','review','move','issue','return','feed','sync','correct','reconcile',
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
      sum(m.qty) filter(where action in ('receive','businessRow','replacement','stageWip')) recorded,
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
