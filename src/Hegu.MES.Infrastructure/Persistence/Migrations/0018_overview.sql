-- Production days follow the factory schedule, including overnight work.
create table overview_rules(
 line int not null references lines, metric text not null check(metric in ('boxes','pending','failures','loss','shipped','downtime')),
 revision int not null check(revision>0), enabled boolean not null,
 threshold numeric(12,2) not null check(threshold>0),
 operation text not null unique references events, note text not null,
 primary key(line,metric,revision)
);
create table overview_actions(
 day date not null,line int not null references lines,metric text not null,
 revision int not null check(revision>0), rule_version int not null,
 threshold numeric(12,2) not null, observed numeric not null,
 state text not null check(state in ('处理中','已处理','已退回')),
 operation text not null unique references events,note text not null,
 primary key(day,line,metric,revision)
);
do $$
declare tbl text;
begin
 foreach tbl in array array['overview_rules','overview_actions'] loop
  execute format('create trigger protect_overview before update or delete on %I for each row execute function preserve_audit()',tbl);
  execute format('create trigger keep_overview before truncate on %I for each statement execute function preserve_audit()',tbl);
 end loop;
end $$;
create index if not exists inspections_overview_time on inspections(at,batch);
create index if not exists shipments_overview_time on shipments(at,batch);
create view overview_limits as
 select l.id as line,m.metric,coalesce(r.revision,0) as revision,coalesce(r.enabled,m.metric='failures') as enabled,
 coalesce(r.threshold,1) as threshold
 from lines l cross join unnest(array['boxes','pending','failures','loss','shipped','downtime']) m(metric)
 left join lateral (select * from overview_rules where line=l.id and metric=m.metric order by revision desc limit 1) r on true;

create function overview_daily(lo date,hi date,selected int)
returns table(day date,line int,boxes bigint,pending bigint,scrap numeric,missing bigint,
 checks bigint,failures bigint,shipped bigint,downtime bigint) language sql stable as $$
 with days as materialized (
   select lo+n d,shift_at(lo+n,false) a,least(shift_at(lo+n+1,false),statement_timestamp()) z
   from generate_series(0,hi-lo) n
 ), facts as (
   select d,r.batch,case when confirmed then qty else 0 end boxes,
    case when confirmed then 0 else qty end pending,case when confirmed then scrap_kg end scrap,
    (confirmed and scrap_kg is null)::int missing,0 checks,0 failures,0 shipped
   from days join reports r on occurred_at>=a and occurred_at<z and not voided
   union all
   select d,i.batch,0,0,null,0,1,(not passed)::int,0 from days join inspections i on i.at>=a and i.at<z
   union all
   select d,s.batch,0,0,null,0,0,0,s.qty from days join shipments s on s.at>=a and s.at<z
 ), totals as (
   select d,o.line,sum(f.boxes) boxes,sum(f.pending) pending,sum(f.scrap) scrap,sum(f.missing) missing,
    sum(f.checks) checks,sum(f.failures) failures,sum(f.shipped) shipped
   from facts f join batches b on b.code=f.batch join orders o on o.code=b.wo
   where not (b.rules ? 'wipMaterial') and (selected=0 or o.line=selected)
   group by d,o.line
 ), stops as (
   select d,m.line,floor(sum(extract(epoch from least(s.ended,z)-greatest(s.started,a)))/60)::bigint mins
   from days join machine_stops s on s.started<z and (s.ended is null or s.ended>a)
    join machines m on m.code=s.machine where selected=0 or m.line=selected group by d,m.line
 )
 select days.d,l.id,coalesce(t.boxes,0),coalesce(t.pending,0),coalesce(t.scrap,0),coalesce(t.missing,0),
    coalesce(t.checks,0),coalesce(t.failures,0),coalesce(t.shipped,0),coalesce(s.mins,0)
 from days cross join lines l left join totals t on t.d=days.d and t.line=l.id
 left join stops s on s.d=days.d and s.line=l.id where selected=0 or l.id=selected
$$;
