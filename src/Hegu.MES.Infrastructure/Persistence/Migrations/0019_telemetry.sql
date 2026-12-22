create table io_bindings(
 machine text references machines(code), revision integer check(revision>0),
 protocol text not null, point text not null, enabled boolean not null, digest text,
 timeout_seconds int not null check(timeout_seconds between 5 and 3600),
 low numeric(14,3), high numeric(14,3), operation text not null unique references events, note text not null,
 primary key(machine,revision),check(low<=high),check(not enabled or digest is not null)
);
create view io_current as select distinct on(machine) * from io_bindings order by machine,revision desc;
create table io_samples(
 machine text, id uuid, revision integer not null, observed timestamptz not null,
 received timestamptz not null default clock_timestamp(), total bigint, rejects bigint, running boolean,
 grams numeric(14,3), fault text, primary key(machine,id), unique(machine,observed),
 foreign key(machine,revision) references io_bindings(machine,revision),
 check(total>=0 and rejects between 0 and total)
);
alter table machine_shifts drop constraint machine_shifts_source_check;
alter table machine_shifts add constraint machine_shifts_source_check check(source in ('设备计数','产线报工','联网采集'));
create table io_evidence(
 operation text primary key references machine_shifts(operation), evidence jsonb not null
);
do $$
declare tbl text;
begin
 foreach tbl in array array['io_bindings','io_samples','io_evidence'] loop
   execute format('create trigger protect_io before update or delete on %I for each row execute function preserve_audit()',tbl);
   execute format('create trigger keep_io before truncate on %I for each statement execute function preserve_audit()',tbl);
 end loop;
end $$;

-- Both counters must bracket a completed shift. Do not guess across a reset or communication gap.
create function io_window(asset text,lo timestamptz,hi timestamptz) returns jsonb language sql stable as $$
 with limits as (
   select s.*,make_interval(secs=>s.timeout_seconds) gap
   from io_current s join machines m on m.code=s.machine
   where s.machine=asset and s.enabled and m.enabled and s.protocol=m.protocol and s.point=m.point
 ), start_point as (
   select max(observed) baseline from io_samples s,limits l where s.machine=asset
    and s.observed between lo-l.gap and lo
 ), series as (
   select s.*,l.gap,l.revision config,lag(s.observed) over w prev,lag(s.total) over w pt,lag(s.rejects) over w pr
   from io_samples s,limits l,start_point b where s.machine=asset and s.observed between b.baseline and hi
   window w as (order by s.observed)
 ), summary as (
   select count(*) n,min(observed) a,max(observed) z,min(total) first_total,max(total) last_total,
      min(rejects) first_bad,max(rejects) last_bad,min(gap) gap,max(config) config,
      bool_or(fault is not null or total is null or rejects is null or revision<>config) invalid,
      bool_or(total<pt or rejects<pr or rejects-pr>total-pt) reset,
      bool_or(observed-prev>gap) interrupted from series
 )
 select jsonb_build_object('start',a,'end',z,'samples',n,'revision',config,
   'first',first_total,'last',last_total,'firstBad',first_bad,'lastBad',last_bad,
   'total',last_total-first_total,'rejects',last_bad-first_bad,
   'issue',case when hi>now() then '班次尚未结束'
     when n<2 or z<hi-gap then '缺少班次边界计数'
     when invalid then '采集异常、缺少计数或班中配置变化'
     when reset then '计数回退或不良增量异常'
     when interrupted then '采样间隔超过离线阈值'
     when last_total-first_total>10000000 then '产量超过单班登记上限' end)
 from summary
$$;
