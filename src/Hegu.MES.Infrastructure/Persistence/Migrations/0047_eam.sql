-- Asset and spare master extensions leave existing rows and their audit records intact.
create table eam_assets(
 machine text primary key references machines(code), loss_rate numeric(12,2) check(loss_rate>=0),
 checklist text not null default '', serial_no text, commissioned date, warranty date, retired date,
 check(warranty>=commissioned),check(retired>=commissioned)
);
create table eam_prices(
 part text primary key references spare_parts(code), unit_cost numeric(12,2) not null check(unit_cost>=0)
);
create table eam_jobs(
 ticket text primary key references repair_jobs(ticket), source text not null check(source in ('安灯','报修','点检','保养')),
 priority text not null check(priority in ('普通','紧急')), andon bigint unique references andon_calls(id),
 loss_rate numeric(12,2) check(loss_rate>=0), check((source='安灯')=(andon is not null))
);
create table eam_used(
 ticket text references repair_jobs(ticket),part text references spare_parts(code),
 unit_cost numeric(12,2) check(unit_cost>=0), primary key(ticket,part)
);
create table eam_effort(
 operation text primary key references events(id),ticket text not null references repair_jobs(ticket),
 minutes int not null check(minutes between 0 and 60000),hourly numeric(12,2) not null check(hourly>=0),
 external_fee numeric(12,2) not null check(external_fee>=0)
);
create index eam_effort_ticket on eam_effort(ticket);
create index eam_stop_ticket on machine_stops(ticket) where ticket is not null;
create index repair_by_update on repair_jobs(updated,ticket) where status='已验收';
do $$
declare tbl text;
begin
 foreach tbl in array array['eam_jobs','eam_used','eam_effort'] loop
  execute format('create trigger protect_eam before update or delete on %I for each row execute function preserve_audit()',tbl);
  execute format('create trigger keep_eam before truncate on %I for each statement execute function preserve_audit()',tbl);
 end loop;
end $$;

-- A missing rate is not a zero price. Rework adds another round of labour.
create view eam_costs as
 select j.ticket,j.machine,j.updated,j.status,e.priority,e.source,e.andon,e.loss_rate,
   work.minutes,work.labor,work.external_fee,parts.spares,parts.unpriced,work.missing,
   case when parts.unpriced=0 and work.missing=0 then work.labor+work.external_fee+parts.spares end direct,
   round(stop.seconds/60,2) downtime,
   case when stop.seconds is not null then round(stop.seconds*e.loss_rate/3600,2) end loss
 from repair_jobs j left join eam_jobs e using(ticket)
 cross join lateral (
    select sum(f.minutes) minutes,sum(round(f.minutes*f.hourly/60,2)) labor,sum(f.external_fee) external_fee,
     count(*) filter(where f.operation is null) missing
    from machine_log l join events a on a.id=l.operation left join eam_effort f on f.operation=l.operation
    where l.ticket=j.ticket and a.action='repairFinish'
 ) work
 cross join lateral (
    select coalesce(sum(p.net*u.unit_cost),0) spares,count(*) filter(where p.net>0 and u.unit_cost is null) unpriced
    from (select part,sum(case when kind='领用' then amount else -amount end) net
          from spare_ledger where ticket=j.ticket group by part) p
    left join eam_used u on u.ticket=j.ticket and u.part=p.part
 ) parts
 cross join lateral (
    select sum(extract(epoch from coalesce(ended,now())-started)) seconds
    from machine_stops where ticket=j.ticket
 ) stop;

-- Use a union of recorded OEE shifts. One fault spanning multiple shifts counts once.
create function eam_reliability(asset text,lo timestamptz,hi timestamptz)
returns table(planned numeric,running numeric,failures bigint,restored bigint,mtbf numeric,mttr numeric)
language sql stable as $$
 with windows as (
   select unnest(range_agg(tstzrange(greatest(s.starts,lo),least(s.ends,hi),'[)'))) as span
   from latest_machine_shifts s where s.machine=asset and s.starts<hi and s.ends>lo
 ), spans as (
   select coalesce(sum(extract(epoch from upper(span)-lower(span))),0) total from windows
 ), losses as (
   select coalesce(sum(extract(epoch from least(coalesce(s.ended,hi),upper(w.span))-greatest(s.started,lower(w.span)))),0) lost,
     count(*) filter(where s.reason='设备故障' and w.span @> s.started) faults
   from windows w join machine_stops s on s.machine=asset and s.started<upper(w.span)
     and (s.ended is null or s.ended>lower(w.span))
 ), repairs as (
   select count(*) completed,avg(extract(epoch from ended-started)) duration from machine_stops
   where machine=asset and reason='设备故障' and ended>=lo and ended<hi
 )
 select round(total/3600,3),round((total-lost)/3600,3),faults,completed,
   round((total-lost)/3600/nullif(faults,0),3),round(duration/3600,3)
 from spans,losses,repairs
$$;
