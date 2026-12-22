-- Backfills must finish version triggers before the same transaction alters those tables.
set constraints all immediate;
create table if not exists materials (
  code text primary key, name text not null, unit text not null, kind text not null,
  days int not null check(days>0)
);
create table if not exists lines (
  id int primary key, name text not null, config jsonb not null default '{}'
);
create table if not exists products (
  code text primary key, name text not null, bom text[] not null,
  rules jsonb not null default '{}'
);
create table if not exists lots (
  code text primary key, material text not null references materials(code),
  supplier text not null, made date not null, expires date not null, frozen boolean not null default false,
  received numeric(18,3) not null check(received>0), qty numeric(18,3) not null check(qty>=0)
);
create table if not exists orders (
  code text primary key, line int not null references lines(id), product text not null references products(code),
  plan integer not null check(plan>0), day date not null default current_date, state text not null default '待开工',
  version int not null default 1, parent text references orders(code)
);
create unique index if not exists running_line on orders(line) where state='生产中';
create table if not exists batches (
  code text primary key, wo text not null references orders(code), version int not null, bom text[] not null,
  rules jsonb not null, config jsonb not null, state text not null default '生产中',
  qty int not null default 0 check(qty>=0), shipped int not null default 0 check(shipped between 0 and qty),
  labeled int not null default 0 check(labeled>=0), started timestamptz default now(), closed timestamptz,
  sample int default 0, released timestamptz, check(labeled<=qty)
);
create unique index if not exists producing_batch on batches(wo) where state='生产中';
create table if not exists allocations (
  id text primary key, batch text not null references batches(code), lot text not null references lots(code),
  device text not null, qty numeric(18,3) not null check(qty>=0), reserved numeric(18,3) not null default 0 check(reserved between 0 and qty),
  unique(batch,lot,device)
);
create table if not exists grants (
  id text primary key, allocation text not null references allocations(id),
  qty int not null check(qty>=0), expires timestamptz not null, active boolean not null default true
);
create table if not exists events (
  id text primary key, action text not null, actor text not null, device text not null,
  wo text, batch text, lot text, qty numeric(18,3) not null default 0, note text not null default '',
  payload jsonb not null default '{}', result jsonb not null default '{}', at timestamptz not null default now()
);
create index if not exists events_lot on events(lot,batch);
create index if not exists events_batch on events(batch,action);
create index if not exists events_time on events(at desc);
create table if not exists reports(
  id text primary key references events(id), batch text not null references batches(code),
  qty int not null check(qty>0), confirmed boolean not null, device text not null
);
create table if not exists inspections(
  id text primary key references events(id), batch text not null references batches(code),
  kind text not null, passed boolean not null, note text not null, photo bytea,
  at timestamptz not null default now()
);
create table if not exists printjobs(
  id text primary key, batch text not null references batches(code), printer text not null,
  qty int not null check(qty>0), state text not null default '待打印', actual int default 0, at timestamptz default now()
);
create table if not exists shipments(
  id text primary key references events(id), batch text not null references batches(code),
  customer text not null, qty int not null check(qty>0), at timestamptz default now()
);
create table if not exists users(
  login text primary key, role text not null, hash text not null
);
create table if not exists settings(id int primary key, offline_minutes int not null check(offline_minutes between 1 and 240));
insert into settings values (1,30) on conflict do nothing;
insert into lines select n, lpad(n::text,2,'0')||' 号线' from generate_series(1,15) n on conflict do nothing;
alter table grants add column if not exists issued timestamptz not null default now();
alter table batches add column if not exists product text references products(code);
update batches b set product=o.product from orders o where b.wo=o.code and b.product is null;
create or replace function copy_product() returns trigger language plpgsql as $$
begin
  new.product := (select product from orders where code=new.wo);
  return new;
end $$;
create or replace trigger snapshot before insert on batches for each row execute function copy_product();
alter table batches add column if not exists due timestamptz;
alter table batches add column if not exists packed int not null default 0 check(packed between 0 and qty);
alter table grants add column if not exists owner_login text;
alter table grants add column if not exists terminal text;
alter table grants add column if not exists blocked boolean not null default false;
alter table lines alter column config set default '{"stations":"投料岗=D01|包装岗=D02"}';
update lines set config=config||'{"stations":"投料岗=D01|包装岗=D02"}'::jsonb where not config?'stations';
update batches b set config=b.config||jsonb_build_object('stations',l.config->>'stations') from orders o join lines l on o.line=l.id where b.wo=o.code and not b.config?'stations';
create unique index if not exists one_grant on grants(allocation) where active;
-- Effective dates belong to the production day. A change to the morning boundary
-- shortens or extends the preceding night, never leaving a gap between shifts.
create table if not exists shift_schedules(
  effective date primary key, morning time not null, evening time not null,
  revision int not null default 1, edited_by text not null,
  check(morning < time '12:00' and evening >= time '12:00' and evening < time '24:00')
);
insert into shift_schedules(effective,morning,evening,edited_by)
 values('1900-01-01','08:00','20:00','system') on conflict do nothing;
create or replace function shift_at(d date,night boolean) returns timestamptz
 language sql stable as $shift$
   select (d + case when night then evening else morning end) at time zone 'Asia/Shanghai'
   from shift_schedules where effective<=d order by effective desc limit 1
 $shift$;
create or replace function production_date(t timestamptz) returns date
 language sql stable as $shift$
   select case when t<shift_at(d,false) then d-1 else d end
   from (select (t at time zone 'Asia/Shanghai')::date d) local_day
 $shift$;
create or replace function set_deadline() returns trigger language plpgsql as $$
begin
  if new.rules->>'mode'='时间' then
    new.due:=new.started+(new.rules->>'limit')::numeric*interval '1 hour';
  elsif new.rules->>'mode'='班次' then
    new.due:=shift_at(production_date(new.started),true);
    if new.due<=new.started then new.due:=shift_at(production_date(new.started)+1,false); end if;
  end if;
  return new;
end $$;
create or replace trigger deadline before insert on batches for each row execute function set_deadline();

-- 0.2: each failed inspection has at most one remedy and one recheck.
-- A failed recheck becomes the next issue. The original evidence is retained.
alter table inspections add column if not exists previous_id text references inspections(id);
alter table inspections add column if not exists details jsonb not null default '{}';
create unique index if not exists inspection_recheck on inspections(previous_id) where previous_id is not null;
create index if not exists inspection_batch_kind on inspections(batch,kind,at desc);
create table if not exists remedies(
    id text primary key references events(id),
    issue text unique not null references inspections(id),
    measure text not null check(length(trim(measure))>0)
);
create or replace view inspection_history as
 select i.id,i.batch,i.kind,i.note,i.passed,i.photo is not null as photo,i.at,
        i.details,i.previous_id,e.actor,e.device,r.id as remedy,r.measure,
        er.actor as corrected_by,er.at as corrected_at,next.id as recheck,
        case when i.passed then '合格' when next.id is not null then '已复验'
             when r.id is null then '待整改' else '待复验' end as status
 from inspections i join events e on e.id=i.id
 left join remedies r on r.issue=i.id left join events er on er.id=r.id
 left join inspections next on next.previous_id=i.id;
create or replace view open_issues as
 select i.* from inspections i where not i.passed and not exists
   (select 1 from inspections j where j.previous_id=i.id);
alter table settings add column if not exists supervisor_enabled boolean not null default false;
alter table events add column if not exists source_device text;
create index if not exists events_source_device on events(batch,lot,source_device);


-- 0.3: inventory versions protect count approvals against intervening movements.
alter table materials add column if not exists kg numeric(14,6) check(kg>0);
alter table lots add column if not exists zone text;
update lots l set zone=case when m.kind='包材' then '包材库' else '原料库' end
 from materials m where l.material=m.code and l.zone is null;
alter table lots alter column zone set not null;
alter table lots add column if not exists revision bigint not null default 1;
create or replace function bump_lot() returns trigger language plpgsql as $$
begin
 if (old.qty,old.zone,old.frozen) is distinct from (new.qty,new.zone,new.frozen) then
   new.revision=old.revision+1;
 end if;
 return new;
end $$;
create or replace trigger stock_revision before update on lots for each row execute function bump_lot();
create table if not exists stock_counts(
 id text primary key references events(id),lot text not null references lots(code),
 zone text not null,revision bigint not null,book numeric(18,3) not null,
 counted numeric(18,3) not null check(counted>=0),status text not null,
 review text unique references events(id)
);
create unique index if not exists one_pending_count on stock_counts(lot) where status='待确认';
create table if not exists partners(
 kind text not null check(kind in ('供应商','客户')),name text not null,primary key(kind,name)
);
insert into partners select distinct '供应商',supplier from lots on conflict do nothing;
insert into partners select distinct '客户',customer from shipments on conflict do nothing;
alter table shipments add column if not exists slip text;
update shipments set slip='SO-OLD-'||id where slip is null;
alter table shipments alter column slip set not null;
create unique index if not exists shipment_slip on shipments(slip);
alter table reports add column if not exists scrap_kg numeric(14,3) check(scrap_kg>=0);
alter table reports add column if not exists loose_kg numeric(14,3) check(loose_kg>=0);

create or replace view count_history as
 select c.*,e.actor,e.at,e.note,r.actor as reviewer,r.at as reviewed_at,r.note as decision,
        l.revision<>c.revision and c.status='待确认' as stale
 from stock_counts c join events e on e.id=c.id join lots l on l.code=c.lot
 left join events r on r.id=c.review;
create or replace view dispatch_notes as
 select s.*,e.actor,b.product,p.name as product_name,b.wo,o.line,b.version
 from shipments s join events e on e.id=s.id join batches b on b.code=s.batch
 join products p on p.code=b.product join orders o on o.code=b.wo;

-- Freeze unit weights at opening; previous batches keep unknown weights.
alter table batches add column if not exists unit_weights jsonb not null default '{}';
create or replace function batch_weights() returns trigger language plpgsql as $weights$
begin
 select coalesce(jsonb_object_agg(code,kg),'{}'::jsonb) into new.unit_weights
 from materials where code=any(new.bom) and kind<>'包材';
 return new;
end $weights$;
create or replace trigger weights before insert on batches for each row execute function batch_weights();

alter table events add column if not exists original_id text references events(id);
create unique index if not exists feed_reversal on events(original_id) where action='undoFeed';
alter table reports add column if not exists voided boolean not null default false;
alter table reports add column if not exists revision int not null default 1;
alter table printjobs add column if not exists opened_at timestamptz;
-- Already opened jobs in earlier versions cannot safely be resized.
update printjobs j set opened_at=e.at from events e where j.opened_at is null
  and e.action='printcheck' and e.batch=j.batch and starts_with(e.note,j.id||' · ');
create or replace view active_inputs as
 select e.id,e.batch,e.lot,e.qty,coalesce(e.source_device,e.device) as source_device
 from events e where e.action in ('feed','sync','correct','reconcile') and e.qty>0
 and not exists(select 1 from events u where u.action='undoFeed' and u.original_id=e.id);

-- All movements are first reduced in their own units. Only food inputs enter mass yield.
create or replace view batch_usage as
 with moves as (
   select e.batch,l.material,
     sum(case when action='remainder' then 0 else e.qty end) as gross,
     sum(case when action='remainder' then e.qty else 0 end) as returned
   from events e join lots l on l.code=e.lot
   where e.action in ('feed','sync','correct','reconcile','remainder','undoFeed') and e.batch is not null
   group by e.batch,l.material
 ), amounts as (
   select b.code batch,m.code material,m.name,m.unit,m.kind,(b.unit_weights->>m.code)::numeric(14,6) kg,
          coalesce(a.gross,0) gross,coalesce(a.returned,0) returned,
          coalesce(a.gross-a.returned,0) net,
          (b.rules->'rates'->>m.code)::numeric*b.qty standard
   from batches b cross join lateral unnest(b.bom) x(code)
   join materials m on m.code=x.code
   left join moves a on a.batch=b.code and a.material=m.code
 )
 select *,net-standard variance,
        case when kind='包材' and net>0 and standard>0
             then round(greatest(net-standard,0)*100/net,2) end packaging_loss_pct
 from amounts;

create or replace view production_totals as
 with inputs as (
  select batch,case when bool_and(kg is not null and net>0) then sum(kg*net) end input_kg,
         string_agg(material,', ' order by material) filter(where kg is null or net<=0) missing
  from batch_usage where kind<>'包材' group by batch
 ), weights as (
  select batch,case when bool_and(scrap_kg is not null) then sum(scrap_kg) end scrap_kg,
         case when bool_and(loose_kg is not null) then sum(loose_kg) end loose_kg
  from reports where confirmed and not voided group by batch
 ), totals as (
  select b.code batch,b.qty,b.state,b.product,b.wo,o.line,b.started,b.closed,
    (b.rules->>'caseKg')::numeric*b.qty output_kg,i.input_kg,i.missing,w.scrap_kg,w.loose_kg
  from batches b join orders o on o.code=b.wo
  left join inputs i on i.batch=b.code left join weights w on w.batch=b.code
 )
 select *,case when input_kg>0 and qty>0 then round(output_kg*100/input_kg,2) end yield_pct
 from totals;

-- 0.4: separate personal accounts from legacy login names.
alter table users add column if not exists full_name text;
alter table users add column if not exists role_key text;
alter table users add column if not exists enabled boolean not null default true;
alter table users add column if not exists emergency boolean not null default false;
alter table users add column if not exists revision int not null default 1;
alter table users add column if not exists failures int not null default 0;
alter table users add column if not exists retry_after timestamptz;
update users set full_name=role,role_key=login where role_key is null;

create table if not exists terminals(
 line int not null references lines(id),device text not null,
 enrollment text unique,expires timestamptz, proof text unique,terminal text unique,
 active boolean not null default false,updated timestamptz not null default now(),
 revision int not null default 1,primary key(line,device)
);
create table if not exists printers(
 name text primary key,exclusive_line int references lines(id),available boolean not null default true,
 revision int not null default 1
);
insert into printers(name) values('包装区 01'),('包装区 02') on conflict do nothing;
insert into printers(name)
 select distinct x from (
    select config->>'printer' as x from lines union select config->>'backup' from lines
    union select config->>'printer' from batches union select config->>'backup' from batches
    union select printer from printjobs where printer<>'未分配'
 ) p where coalesce(x,'')<>'' on conflict do nothing;
alter table printjobs add column if not exists revision int not null default 1;
alter table printjobs add column if not exists origin text references printjobs(id);
alter table events add column if not exists full_name text;

alter table orders alter column day set default production_date(now());

create table if not exists device_faults(
  id text primary key references events(id),line int not null references lines(id),device text not null,
  reason text not null,actor text not null,reported timestamptz not null default now(),
  closed_by text,closed timestamptz
);
create unique index if not exists open_fault on device_faults(line,device) where closed is null;
create table if not exists scanner_trials(
 id text primary key, line int not null,device text not null, terminal_revision int not null,
 actor text not null, mode text not null check(mode in ('扫码枪','相机')),
 expected text not null, started timestamptz not null default now(), finished timestamptz,
 passed boolean,note text,
 foreign key(line,device) references terminals(line,device)
);
create index if not exists scanner_trials_latest on scanner_trials(line,device,terminal_revision,started desc);
create table if not exists printer_trials(
  id text primary key references events(id),printer text not null references printers(name),
  revision int not null, token text not null unique, actor text not null,
  started timestamptz not null default now(), finished timestamptz, passed boolean, note text
);

-- Older report notes contain free text, so retain the original server timestamp.
alter table reports add column if not exists occurred_at timestamptz;
update reports r set occurred_at=e.at from events e where r.id=e.id and r.occurred_at is null;
alter table reports alter column occurred_at set not null;
alter table reports alter column occurred_at set default now();
create index if not exists reports_production_time on reports(occurred_at,batch);
create index if not exists reports_batch_time on reports(batch,occurred_at desc);

create table if not exists shift_handoffs(
  day date not null, shift text not null check(shift in ('白班','夜班')),
  line int not null references lines(id),
  submitted_by text not null, submitted_name text not null, submitted_at timestamptz not null default now(),
  summary text not null, snapshot jsonb not null,
  accepted_by text, accepted_name text, accepted_at timestamptz, receipt text,
  primary key(day,shift,line), check(accepted_by<>submitted_by),
  check((accepted_by is null)=(accepted_at is null))
);
create index if not exists shift_open on shift_handoffs(day,line) where accepted_by is null;

-- Each data source gets a fresh token on commit. No sequence watermark can skip a late commit.
-- 0.9: old receipts without a timestamp precede newly recorded stock.
alter table lots add column if not exists received_at timestamptz;
update lots l set received_at=e.received_at from
 (select lot,min(at) received_at from events where action='receive' group by lot) e
 where l.code=e.lot and l.received_at is null;
alter table printjobs add column if not exists spool text;
alter table printjobs add column if not exists dispatch_note text;
create index if not exists dispatch_pending on printjobs(at) where state in ('待发送','发送中');
create table if not exists stock_policy(
 id int primary key check(id=1),method text not null check(method in ('FEFO','FIFO')),
 warning int not null check(warning between 1 and 365),critical int not null check(critical between 1 and warning),
 mandatory boolean not null, revision int not null default 1
);
insert into stock_policy values(1,'FEFO',30,7,false,1) on conflict do nothing;
create or replace view stock_priority as
 select l.*, first_value(code) over (
   partition by material order by (not frozen and expires>=current_date and qty>0) desc,
   case when p.method='FEFO' then expires end,
   received_at nulls first,expires,code
 ) preferred_code
 from lots l cross join stock_policy p;
create table if not exists incident_work(
 incident text primary key,owner text not null,note text not null default '',
 updated timestamptz not null default now(),revision int not null default 1
);
-- 1.0: a hold applies to one completed batch. Closing a confirmed recall never restores sellable stock.
create table if not exists recalls(
 id text primary key references events(id),batch text not null references batches(code),
 status text not null default '隔离中' check(status in ('隔离中','召回中','已排除','已结案')),
 opened_by text not null,reason text not null,opened_at timestamptz not null default now(),
 revision int not null default 1, last_by text not null,last_note text not null, updated timestamptz not null default now(),
 confirmed_by text, isolated_by text, isolation text, isolated_at timestamptz
);
create unique index if not exists one_recall on recalls(batch) where status<>'已排除';
create table if not exists recall_shipments(
 recall text not null references recalls(id),shipment text not null references shipments(id),
 notified_by text,notified_at timestamptz,evidence text,
 recovered int not null default 0 check(recovered>=0), disposed int not null default 0 check(disposed>=0),
 primary key(recall,shipment)
);
create table if not exists recall_history(
 id text primary key references events(id),recall text not null references recalls(id),
 revision int not null, unique(recall,revision)
);
create index if not exists shipments_batch on shipments(batch);
create index if not exists shipments_time on shipments(at);
create index if not exists inspections_time on inspections(at);
create index if not exists orders_plan_day on orders(day);
create or replace view recall_summary as
 select r.*,b.qty,b.shipped,b.qty-b.shipped onsite,b.product,b.wo,
 (select coalesce(json_agg(t order by t.slip),'[]') from
    (select s.slip,s.customer,s.qty,s.at,x.notified_by,x.notified_at,x.evidence,x.recovered,x.disposed
     from recall_shipments x join shipments s on s.id=x.shipment where x.recall=r.id) t) as deliveries,
 (select json_agg(t order by t.revision desc) from
    (select h.revision,e.at,e.action,e.actor,e.note,e.qty from recall_history h join events e on e.id=h.id where h.recall=r.id) t) history
 from recalls r join batches b on b.code=r.batch;
create table if not exists access_log(
 id bigint generated always as identity primary key,at timestamptz not null default now(),
 login text not null,onsite boolean not null, outcome text not null
);
-- The original transaction may finish the event receipt. Committed rows are append-only.
create or replace function preserve_audit() returns trigger language plpgsql as $audit$
begin
 if tg_op='UPDATE' and old.xmin=pg_current_xact_id()::xid then return new; end if;
 raise exception 'audit history is append-only' using errcode='42501';
end $audit$;
create or replace trigger protect_events before update or delete on events for each row execute function preserve_audit();
create or replace trigger keep_events before truncate on events for each statement execute function preserve_audit();
create or replace trigger protect_access before update or delete on access_log for each row execute function preserve_audit();
create or replace trigger keep_access before truncate on access_log for each statement execute function preserve_audit();
create or replace view open_incidents as
 select 'qc:'||id as key,'质检' as category,1 as severity,batch as code,'qc' as page,
   kind||'不合格 · '||status as title,note as detail from inspection_history where status in ('待整改','待复验')
 union all select 'recall:'||id,'召回',1,batch,'recalls',status,reason from recalls where status in ('隔离中','召回中')
 union all select 'grant:'||g.id,'离线',1,a.batch,'reports',
   case when g.blocked then '冻结授权待核账' else '授权到期未交账' end,a.device||' · '||a.lot
   from grants g join allocations a on a.id=g.allocation where g.active and (g.blocked or g.expires<=now())
 union all select 'device:'||id,'设备',1,line||' 号线 · '||device,'config','设备故障',reason from device_faults where closed is null
 union all select 'print:'||id||':'||revision,'打印',2,batch,'print',state,printer||' · '||qty||' 张 '||coalesce(dispatch_note,'')
   from printjobs where state in ('待恢复','待核实')
 union all select 'count:'||id,'盘点',2,lot,'stock','盘点待确认','核对账面与实盘数量' from stock_counts where status='待确认'
 union all select 'lot:'||md5(l.code)||':'||case when l.frozen then 'hold:'||coalesce(
     (select md5(e.id) from events e where e.action='freeze' and e.lot=l.code order by at desc,id desc limit 1),'legacy')
     when l.expires<current_date then 'expired' else 'soon' end,
   '物料',case when l.frozen or l.expires<current_date then 1 else 2 end,l.code,'stock',
   case when l.frozen then '物料已冻结' when l.expires<current_date then '物料已过期' else '物料即将到期' end,
   l.material||' · 有效期至 '||l.expires
   from lots l cross join stock_policy p where (l.frozen or l.expires<=current_date+p.critical)
   and (l.qty>0 or exists(select 1 from allocations a where a.lot=l.code and a.qty>0));

create table if not exists sync_version(
 singleton boolean primary key check(singleton), epoch uuid not null default gen_random_uuid(),
 versions jsonb not null default '{}'
);
insert into sync_version(singleton) values (true) on conflict do nothing;
create or replace function touch_version() returns trigger language plpgsql as $$
declare marker text := 'mes.changed_' || tg_table_name;
begin
  if tg_table_name='users' and tg_op='UPDATE' then
    if new.revision=old.revision then return null; end if;
  end if;
  if current_setting(marker,true)='yes' then return null; end if;
  perform set_config(marker,'yes',true);
  perform pg_notify('hegu_change',current_schema());
  update sync_version set versions=versions||jsonb_build_object(tg_table_name,gen_random_uuid()) where singleton;
  return null;
end $$;
do $$
declare source text;
begin
  foreach source in array array['users','terminals','printers','materials','products','lines','lots',
    'partners','stock_counts','orders','batches','allocations','grants','reports','inspections','remedies',
    'printjobs','shipments','settings','events','shift_handoffs','shift_schedules','device_faults','printer_trials','stock_policy','incident_work','recalls','recall_shipments','recall_history','scanner_trials']
  loop
    execute format('drop trigger if exists mes_version on %I',source);
    execute format('create constraint trigger mes_version after insert or update or delete on %I
      deferrable initially deferred for each row
      when (current_setting(''mes.bulk_transfer'',true) is distinct from ''yes'') execute function touch_version()', source);
  end loop;
end $$;
create index if not exists events_production on events(batch,lot) where batch is not null and action in ('feed','sync','correct','reconcile','remainder','undoFeed');
create index if not exists events_cursor on events(at desc,id desc);
create index if not exists events_report_batch on events(batch,at desc) where action='report';
set constraints all deferred;

-- A running slot is owned by a PostgreSQL session lock. A replacement worker can
-- reclaim it after a disconnect. The final status and all business rows commit together.
create table if not exists transfers(
 id uuid primary key,actor text not null,role_key text not null,actor_version text not null,full_name text not null,
 kind text not null,format text not null,params jsonb not null default '{}',
 digest text,source text,note text not null default '',stage text not null,status text not null default '排队中',
 done integer not null default 0,total integer not null default 0,errors integer not null default 0,
 message text not null default '',artifact text,slot int,attempt int not null default 0,
 created timestamptz not null default now(),updated timestamptz not null default now(),expired boolean not null default false
);
create index if not exists transfers_actor on transfers(actor,created desc);
create unique index if not exists transfers_source on transfers(digest) where digest is not null and status not in ('已取消','有错误','失败','已过期');
create unique index if not exists transfers_slot on transfers(slot) where slot is not null;
create table if not exists transfer_guard(id boolean primary key default true check(id),until_at timestamptz not null default '-infinity');
insert into transfer_guard default values on conflict do nothing;
create index if not exists orders_paging on orders(day desc,code desc);
create index if not exists lots_paging on lots(expires,code);
create or replace function transfer_signal() returns trigger language plpgsql as $notify$
begin
 perform pg_notify('hegu_transfer',json_build_array(current_schema(),new.actor)::text);
 return null;
end $notify$;
create or replace trigger transfer_notice after insert or update on transfers for each row execute function transfer_signal();

create index if not exists lots_fefo on lots(material,expires,received_at nulls first,code) where not frozen and qty>0;
create index if not exists lots_fifo on lots(material,received_at nulls first,expires,code) where not frozen and qty>0;
create index if not exists lots_warning on lots(expires) where qty>0;
create index if not exists lots_frozen on lots(code) where frozen;
create index if not exists orders_active on orders(code) where state='生产中';
create index if not exists batches_wo on batches(wo);
create index if not exists allocation_lot on allocations(lot);
create index if not exists printjobs_paging on printjobs(at desc,id desc);
create index if not exists partner_paging on partners(name,kind);
create or replace function first_stock(mat text,policy text) returns text language sql stable as $first$
  select case when policy='FIFO' then
    (select code from lots where material=mat and qty>0 and not frozen and expires>=current_date
      order by received_at nulls first,expires,code limit 1)
  else
    (select code from lots where material=mat and qty>0 and not frozen and expires>=current_date
      order by expires,received_at nulls first,code limit 1)
  end
$first$;

-- One release or shipment event per committed operation. Keep delivered rows
-- briefly for diagnostics. The immutable business ledger is retained separately.
create table if not exists domain_outbox(
    operation text not null references events(id) deferrable initially deferred,
    kind text not null, payload jsonb not null,
    created timestamptz not null default clock_timestamp(),
    published timestamptz,
    primary key(operation,kind)
);
create index if not exists domain_pending on domain_outbox(created) where published is null;
create index if not exists domain_published on domain_outbox(published) where published is not null;
