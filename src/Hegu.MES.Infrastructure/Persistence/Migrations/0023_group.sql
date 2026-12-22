-- Each existing installation becomes its own independent group. Branch APIs use their own search_path.
create table group_identity(singleton boolean primary key check(singleton), hub text not null, site text not null, name text not null);
insert into group_identity values(true,current_schema(),'MAIN','禾谷食品一厂');
create table group_nodes(
 code text primary key,name text not null,parent text references group_nodes(code),space text unique,
 created timestamptz not null default clock_timestamp(), actor text not null, note text not null
);
insert into group_nodes(code,name,parent,space,actor,note) values
 ('ROOT','禾谷集团',null,null,'system','初始组织'),('MAIN','禾谷食品一厂','ROOT',current_schema(),'system','原有工厂');
create table group_access(
 login text not null,site text not null references group_nodes,revision int not null,enabled boolean not null,
 actor text not null,note text not null,operation text not null unique references events(id) deferrable initially deferred,
 created timestamptz not null default clock_timestamp(),primary key(login,site,revision)
);
create view group_rights as select distinct on(login,site) * from group_access order by login,site,revision desc;
create table group_documents(
 ticket text primary key,kind text not null check(kind in ('标准','计划','调拨')),origin text not null references group_nodes,
 destination text not null references group_nodes,check(origin<>destination),payload jsonb not null,
 actor text not null,note text not null,created timestamptz not null default clock_timestamp(),
 operation text not null unique references events(id) deferrable initially deferred
);
create index group_destination on group_documents(destination,created desc);
create index group_origin on group_documents(origin,created desc);
create table group_steps(
 ticket text references group_documents,revision int not null,status text not null,
 site text not null references group_nodes,operation text not null,actor text not null,note text not null,
 payload jsonb not null,created timestamptz not null default clock_timestamp(),
 primary key(ticket,revision),unique(site,operation)
);
create view group_board as
 select d.*,coalesce(s.status,'待处理') status,coalesce(s.revision,0) revision,
    s.payload result,s.created handled,s.actor handler,s.note reply,
    (select p.payload from group_steps p where p.ticket=d.ticket and p.status='在途') shipment
 from group_documents d left join lateral
    (select * from group_steps x where x.ticket=d.ticket order by revision desc limit 1) s on true;
do $$
declare t text;
begin
 foreach t in array array['group_nodes','group_access','group_documents','group_steps'] loop
  execute format('create trigger protect_group before update or delete on %I for each row execute function preserve_audit()',t);
  execute format('create trigger keep_group before truncate on %I for each statement execute function preserve_audit()',t);
 end loop;
end $$;
create table group_inbound(
    lot text primary key references lots,origin_space text not null,origin_lot text not null,ticket text not null unique
);
create trigger protect_group_inbound before update or delete on group_inbound for each row execute function preserve_audit();
create trigger keep_group_inbound before truncate on group_inbound for each statement execute function preserve_audit();
-- Follow the actual receipt chain, never assume lot numbers are unique across plants.
create function group_frozen(p_lot text,locking boolean) returns boolean language plpgsql set search_path from current as $$
declare s text; source_lot text; blocked boolean; next_space text; next_lot text;
begin
 select origin_space,origin_lot into s,source_lot from group_inbound where lot=p_lot;
 while s is not null loop
  execute format('select l.frozen,g.origin_space,g.origin_lot from %I.lots l left join %I.group_inbound g on g.lot=l.code where l.code=$1',s,s)
   || case when locking then ' for share of l' else '' end into blocked,next_space,next_lot using source_lot;
  if blocked is distinct from false then return true; end if;
  s:=next_space; source_lot:=next_lot;
 end loop;
 return false;
end $$;
create or replace view q_board as
 select t.*,s.samples,s.accept,s.tests,s.retention,o.line,l.zone,l.supplier,b.wo,
 coalesce(i.verdict,b.state,case when l.frozen then '待检' else '已解冻' end) physical,coalesce(l.received,b.qty) quantity
 from q_tasks t join q_specs s using(stage,item,version)
 left join batches b on t.stage<>'IQC' and b.code=t.target left join orders o on b.wo=o.code
 left join lots l on t.stage='IQC' and l.code=t.target left join incoming_lots i on i.lot=l.code;
-- Compare the complete BOM and all material fields, including weights and shelf life.
create view group_recipes as
 select p.code,to_jsonb(p) product,
   (select jsonb_agg(to_jsonb(m) order by m.code collate "C") from materials m where m.code=any(p.bom)) materials
 from products p;

create or replace view lot_movements as
select e.id,e.at,e.lot,e.action,e.batch,e.actor,coalesce(nullif(e.source_device,''),e.device) device,
       e.note,e.qty,
       case when action in ('receive','poReceive','groupReceive','businessRow','replacement','stageWip','groupBack','review','return','remainder') then qty
            when action in ('issue','supplierReturn','groupShip') then -qty else 0 end warehouse,
       case when action='issue' then qty
            when action in ('return','feed','sync','correct','reconcile','undoFeed') then -qty else 0 end line,
       case when action in ('feed','sync','correct','reconcile','undoFeed') then qty
            when action='remainder' then -qty else 0 end consumed
from events e
where lot is not null and action in
 ('receive','poReceive','groupReceive','businessRow','replacement','stageWip','groupShip','groupBack','supplierReturn','count','review','move','issue','return','feed','sync','correct','reconcile',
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
      sum(m.qty) filter(where action in ('receive','poReceive','groupReceive','businessRow','replacement','stageWip')) recorded,
      sum(m.warehouse) filter(where action in ('review','groupShip','groupBack')) adjusted,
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
       (select c.id from stock_counts c where c.lot=l.code and c.status='待确认'),l.frozen or upstream_frozen(l.code) or group_frozen(l.code,false),t.supplierreturned
from lots l cross join totals t where l.code=p_lot
$balance$;
