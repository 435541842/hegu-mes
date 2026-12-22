-- Pick faces are a policy over existing bins. The lot ledger remains authoritative.
create table wh_rules(
 bin text references storage_bins(code), revision int not null check(revision>0),
 material text not null references materials(code), minimum numeric(18,3) not null check(minimum>=0),
 target numeric(18,3) not null check(target>minimum), enabled boolean not null,
 operation text not null unique references events(id) deferrable initially deferred,
 primary key(bin,revision)
);
create view wh_current as select distinct on(bin) * from wh_rules order by bin,revision desc;
create table wh_tasks(
 task text primary key references events(id) deferrable initially deferred,
 kind text not null check(kind in ('AGV','RFID','电子标签')),
 pallet text not null references storage_pallets(code),revision int not null,
 origin text not null references storage_bins(code),destination text references storage_bins(code),
 qty numeric(18,3) not null check(qty>0),created timestamptz not null default now(),
 check((kind='AGV')=(destination is not null) and (destination is null or origin<>destination))
);
create index wh_pallet on wh_tasks(pallet);
create index wh_target on wh_tasks(destination) where destination is not null;
create index wh_queue on wh_tasks(kind,created,task);
create table wh_steps(
 task text references wh_tasks(task),stage text not null check(stage in ('领取','回报','结案')),
 claim uuid unique,success boolean,detail text not null default '',observed text not null default '',
 operation text unique references events(id) deferrable initially deferred, created timestamptz not null default now(),
 primary key(task,stage),check((stage='领取')=(claim is not null) and (stage='结案')=(operation is not null)
 and (stage='回报')=(success is not null))
);
create trigger protect_wh_rules before update or delete on wh_rules for each row execute function preserve_audit();
create trigger protect_wh_tasks before update or delete on wh_tasks for each row execute function preserve_audit();
create trigger protect_wh_steps before update or delete on wh_steps for each row execute function preserve_audit();
create trigger keep_wh_rules before truncate on wh_rules for each statement execute function preserve_audit();
create trigger keep_wh_tasks before truncate on wh_tasks for each statement execute function preserve_audit();
create trigger keep_wh_steps before truncate on wh_steps for each statement execute function preserve_audit();

create view wh_status as
 select t.*,b.warehouse,c.claim,c.created claimed,r.created reported,r.success,r.observed,r.detail,
 f.operation closed_by, f.created closed,
 case when f.operation is not null then f.detail when r.success=false then '执行异常'
 when r.success and t.kind='RFID' then '核验通过' when r.success then '待扫码确认'
 when c.claim is not null then '执行中' else '待领取' end status,
 f.operation is null and not(t.kind='RFID' and r.success is true) active
 from wh_tasks t join storage_bins b on b.code=t.origin
 left join wh_steps c on c.task=t.task and c.stage='领取'
 left join wh_steps r on r.task=t.task and r.stage='回报'
 left join wh_steps f on f.task=t.task and f.stage='结案';

create view wh_bins as
 select b.*,coalesce(h.held,0) held,b.free-coalesce(h.held,0) available,
 r.material,r.minimum,r.target,r.enabled replenishing,coalesce(r.revision,0) rule_revision
 from bin_usage b left join wh_current r on r.bin=b.code
 left join (select destination,count(*) held from wh_status where active and destination is not null group by destination) h on h.destination=b.code;

create view wh_supply as
 select b.*,m.name,m.unit,s.balance,s.blocked_qty,greatest(0,b.target-s.balance) gap,
 s.balance<=b.minimum low,policy.method
 from wh_bins b join materials m on m.code=b.material
 join stock_policy policy on policy.id=1
 cross join lateral (
   select coalesce(sum(p.qty) filter(where a.blocked is null and j.task is null),0) balance,
    coalesce(sum(p.qty) filter(where a.blocked is not null or j.task is not null),0) blocked_qty
   from storage_pallets p join storage_stock a on a.kind='物料' and a.source=p.lot
   left join wh_status j on j.pallet=p.code and j.active
   where p.bin=b.code and p.qty>0 and a.sku=b.material
 ) s where b.enabled and b.replenishing;

