-- Calls are work requests. They never mutate line_cases, equipment or material state.
create table andon_policy(
 line int primary key references lines(id), minutes int not null check(minutes between 1 and 240),
 revision int not null check(revision>0)
);
create table andon_calls(
 id bigint generated always as identity primary key,
 line int not null references lines(id), station text not null, device text not null, batch text,
 kind text not null check(kind in ('缺料','设备','质量','其他')), caller text not null,
 summary text not null, owner text, state text not null default '待响应',
 revision int not null default 1, opened timestamptz not null, due timestamptz not null,
 responded timestamptz, resolved timestamptz, closed timestamptz, rating int check(rating between 1 and 5),
 check(due>opened and revision>0 and owner<>caller),
 check(state in ('待响应','处理中','待评价','已关闭','已撤销')),
 check((closed is not null)=(state in ('已关闭','已撤销'))),
 check((rating is not null)=(state='已关闭')),
 check((responded is not null)=(state in ('处理中','待评价','已关闭'))),
 check((resolved is not null)=(state in ('待评价','已关闭'))),
 check(responded is null or owner is not null)
);
create unique index andon_open_device on andon_calls(line,device,kind) where closed is null;
create index andon_active on andon_calls(due,id) where state='待响应';
create index andon_by_line on andon_calls(line,id desc);
create index andon_period on andon_calls(opened,line);
create table andon_events(
 operation uuid primary key, signature text not null, ticket bigint references andon_calls(id),
 line int not null references lines(id), revision int not null, action text not null,
 actor text not null, owner text, note text not null, state text not null, rating int,
 created timestamptz not null default clock_timestamp(), unique(ticket,revision)
);
create unique index andon_settings_log on andon_events(line,revision) where ticket is null;
create trigger protect_andon before update or delete on andon_events for each row execute function preserve_audit();
create trigger keep_andon before truncate on andon_events for each statement execute function preserve_audit();

create view andon_stations as
 select l.id line,trim(split_part(part,'=',1)) station,trim(d) device
 from lines l cross join lateral unnest(string_to_array(l.config->>'stations','|')) part
 cross join lateral unnest(string_to_array(split_part(part,'=',2),',')) d
 where trim(d)<>'' and trim(split_part(part,'=',1))<>'';

create or replace function notice_event_live(a ops_alerts, event_no int) returns boolean
language sql stable as $$
 select case when a.active and (a.code like 'stop-%' or a.code like 'linecase-%' or a.code like 'andon-%') then event_no=1
   else a.revision=event_no end
$$;
