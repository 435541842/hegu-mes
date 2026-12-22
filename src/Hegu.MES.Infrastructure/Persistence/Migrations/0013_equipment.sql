-- Machine assets are distinct from paired scan terminals.
create table machines(
 code text primary key,name text not null,line int not null references lines(id),model text not null,
 owner_name text not null,unit text not null,ideal numeric(12,3) not null check(ideal>0),
 inspect_days int not null check(inspect_days>0),maintain_days int not null check(maintain_days>0),
 inspect_due date not null,maintain_due date not null,instructions text not null,
 protocol text not null,point text not null,enabled boolean not null,revision int not null default 1
);
create index machine_line on machines(line,code);
create table repair_jobs(
 ticket text primary key,machine text not null references machines(code),description text not null,reporter text not null,
 status text not null check(status in ('待派工','维修中','待验收','已验收')),assignee text,finisher text,reviewer text,
 revision int not null default 1,created timestamptz not null default now(),updated timestamptz not null default now()
);
create index repair_queue on repair_jobs(machine,status,created);
create table machine_stops(
 code text primary key,machine text not null references machines(code),reason text not null,
 started timestamptz not null,ended timestamptz,ticket text references repair_jobs(ticket),
 opened text not null references events(id),closed text references events(id),check(ended>started)
);
create index machine_stop_time on machine_stops(machine,started,ended);
create unique index one_current_stop on machine_stops(machine) where ended is null;
create table machine_log(
 operation text primary key references events(id),machine text not null references machines(code),
 ticket text references repair_jobs(ticket),details jsonb not null,created timestamptz not null default now()
);
create index machine_journal on machine_log(machine,created desc);
create index job_journal on machine_log(ticket,created desc);
create table spare_parts(
 code text primary key,name text not null,unit text not null,minimum int not null check(minimum>=0),
 balance int not null default 0 check(balance>=0),revision int not null default 1
);
create table spare_ledger(
 operation text primary key references events(id),part text not null references spare_parts(code),
 ticket text references repair_jobs(ticket),kind text not null check(kind in ('入库','领用','退回')),
 amount int not null check(amount>0),balance int not null check(balance>=0),
 voucher text not null,created timestamptz not null default now(),
 check((kind='入库')=(ticket is null))
);
create unique index spare_unique on spare_ledger(kind,lower(voucher));
create index spare_ticket on spare_ledger(ticket,part);
create table machine_shifts(
 operation text primary key references events(id),machine text not null references machines(code),
 day date not null,shift text not null check(shift in ('白班','夜班')),
 starts timestamptz not null,ends timestamptz not null,check(ends>starts),
 ideal numeric(12,3) not null check(ideal>0),source text not null check(source in ('设备计数','产线报工')),
 total int not null check(total>=0),rejects int not null check(rejects between 0 and total),
 revision int not null,unique(machine,day,shift,revision)
);
do $$
declare tbl text;
begin
 foreach tbl in array array['machine_log','spare_ledger','machine_shifts'] loop
  execute format('create trigger protect_equipment before update or delete on %I for each row execute function preserve_audit()',tbl);
  execute format('create trigger keep_equipment before truncate on %I for each statement execute function preserve_audit()',tbl);
 end loop;
end $$;
create function equipment_output(line_id int,lo timestamptz,hi timestamptz) returns bigint language sql stable as $$
 select coalesce(sum(r.qty),0) from reports r join batches b on b.code=r.batch join orders o on o.code=b.wo
 where o.line=line_id and r.confirmed and not r.voided and r.occurred_at>=lo and r.occurred_at<hi
$$;
create view latest_machine_shifts as
 select distinct on(machine,day,shift) * from machine_shifts order by machine,day,shift,revision desc;
create view machine_metrics as
 select s.*,m.name,m.line,m.unit,e.actor,e.note,
 extract(epoch from s.ends-s.starts) planned,coalesce(t.lost,0) lost,coalesce(t.reasons,'[]') reasons,
 case when s.source='产线报工' then equipment_output(m.line,s.starts,s.ends) end reported
 from latest_machine_shifts s join machines m on m.code=s.machine join events e on e.id=s.operation
 left join lateral (
   select sum(seconds) lost,json_agg(v order by seconds desc,reason) reasons from (
     select reason,sum(extract(epoch from least(coalesce(ended,s.ends),s.ends)-greatest(started,s.starts))) seconds
     from machine_stops where machine=s.machine and started<s.ends and (ended is null or ended>s.starts) group by reason
   ) v
 ) t on true;
