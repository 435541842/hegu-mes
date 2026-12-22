-- A case remains open even if its initiating fault disappears.
create table line_cases(
 id bigint generated always as identity primary key,
 line int not null references lines(id),batch text references batches(code),
 cause text not null, reason text not null, reporter text not null, owner text not null,
 opened timestamptz not null default clock_timestamp(), due timestamptz not null,
 revision integer not null default 1 check(revision>0),
 applicant text, reviewer text, resumed timestamptz,
 check((resumed is null)=(reviewer is null)),
 check(reviewer is null or (applicant is not null and applicant<>reviewer))
);
create unique index one_line_case on line_cases(line) where resumed is null;
create index line_case_archive on line_cases(line,id desc);
create table line_case_events(
 ticket bigint not null references line_cases, revision integer not null,
 operation uuid not null unique, signature text not null, action text not null,
 actor text not null, owner text not null, note text not null,
 risks jsonb not null, created timestamptz not null default clock_timestamp(),
 shift text not null default (production_date(now())::text ||
   case when now()>=shift_at(production_date(now()),true) then ' 夜班' else ' 白班' end),
 primary key(ticket,revision)
);
create trigger protect_line_log before update or delete on line_case_events
 for each row execute function preserve_audit();
create trigger keep_line_log before truncate on line_case_events
 for each statement execute function preserve_audit();

create view line_risks(line,kind,ref,summary) as
 select distinct t.line,'物料冻结','F-'||s.id,'现场冻结单未解冻'
 from stop_orders s join stop_tasks t on t.ticket=s.id where s.released is null
 union all
 select o.line,'食安质检',i.id,i.batch||' · '||i.kind||' 未复验通过'
 from open_issues i join batches b on b.code=i.batch join orders o on o.code=b.wo
 where b.state='生产中'
 union all
 select o.line,'质量隔离',q.stage||'/'||q.target,q.target||' · '||q.stage||' '||q.status
 from q_tasks q join batches b on b.code=q.target join orders o on o.code=b.wo
 where q.stage in ('IPQC','FQC') and q.status not in ('合格','待检') and b.state='生产中'
 union all
 select o.line,'批次隔离',r.id,r.batch||' · '||r.status
 from recalls r join batches b on b.code=r.batch join orders o on o.code=b.wo
 where r.status in ('隔离中','召回中') and b.state='生产中'
 union all
 select line,'工位故障',id,device||' · 故障未恢复' from device_faults where closed is null
 union all
 select m.line,'设备停机',s.code,m.code||' · 停机未结束'
 from machine_stops s join machines m on m.code=s.machine where s.ended is null
 union all
 select m.line,'设备维修',r.ticket,m.code||' · '||r.status
 from repair_jobs r join machines m on m.code=r.machine where r.status<>'已验收'
 union all
 select o.line,'离线核账',g.id,a.batch||' · '||a.device||' 未交账'
 from grants g join allocations a on a.id=g.allocation join batches b on b.code=a.batch
 join orders o on o.code=b.wo where g.active and (g.blocked or g.expires<=now() or
   exists(select from line_cases c where c.line=o.line and c.resumed is null));

-- Serialize new risk records against the final check on the same physical line.
create function lock_risk_line() returns trigger language plpgsql as $$
declare target_line int;
begin
 if tg_table_name='stop_tasks' then target_line:=new.line;
 elsif tg_table_name in ('repair_jobs','machine_stops') then
    select line into target_line from machines where code=new.machine;
 elsif tg_table_name='q_tasks' then
    if new.stage='IQC' then return new; end if;
    select o.line into target_line from batches b join orders o on o.code=b.wo where b.code=new.target;
 else
    select o.line into target_line from batches b join orders o on o.code=b.wo where b.code=new.batch;
 end if;
 perform 1 from lines where id=target_line for key share;
 return new;
end $$;
create trigger risk_line before insert on stop_tasks for each row execute function lock_risk_line();
create trigger risk_line before insert on inspections for each row when(not new.passed) execute function lock_risk_line();
create trigger risk_line before insert or update of status on recalls for each row execute function lock_risk_line();
create trigger risk_line before update of status on q_tasks for each row execute function lock_risk_line();
create trigger risk_line before insert on repair_jobs for each row execute function lock_risk_line();
create trigger risk_line before insert on machine_stops for each row execute function lock_risk_line();

create or replace function notice_event_live(a ops_alerts, event_no int) returns boolean
language sql stable as $$
 select case when a.active and (a.code like 'stop-%' or a.code like 'linecase-%') then event_no=1
   else a.revision=event_no end
$$;
