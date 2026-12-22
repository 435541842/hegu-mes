create table notify_rules(
 rehearsal boolean not null, severity text not null check(severity in ('严重','关注')),
 revision int not null, operation uuid not null unique, actor text not null,
 enabled boolean not null, spec jsonb not null, routes jsonb not null,
 created timestamptz not null default clock_timestamp(),
 primary key(rehearsal,severity,revision)
);
create view notify_current as select distinct on(rehearsal,severity) * from notify_rules
 order by rehearsal,severity,revision desc;
create table notify_queue(
 seq bigint generated always as identity primary key, id uuid not null unique,
 rehearsal boolean not null, severity text not null, policy int not null,
 alert bigint not null, event int not null, stage int not null check(stage between 0 and 2),
 shift text not null, target text not null, channel text not null, stamp text not null, body text not null,
 due timestamptz not null, next_at timestamptz not null, updated timestamptz not null default clock_timestamp(),
 state text not null default '待发送' check(state in ('待发送','发送中','待重试','已受理','已失败','已取消')),
 attempts int not null default 0, lease uuid, message text not null default '',
 unique(alert,event,stage,target),
 foreign key(alert,event) references ops_alert_events(alert,revision),
 foreign key(rehearsal,severity,policy) references notify_rules(rehearsal,severity,revision)
);
create index notify_due on notify_queue(rehearsal,next_at,seq) where state in ('待发送','发送中','待重试');
create index notify_recent on notify_queue(rehearsal,seq desc);
create index notify_status on notify_queue(rehearsal,state,seq desc);
create index notify_inbox on notify_queue(rehearsal,target,updated desc) where state='已受理' and channel='站内信';
create table notify_history(
 seq bigint generated always as identity primary key, job bigint not null references notify_queue,
 operation uuid unique, actor text not null, state text not null, attempt int not null,
 message text not null, created timestamptz not null default clock_timestamp()
);
create index notify_attempts on notify_history(job,seq desc);
create trigger notify_rules_locked before update or delete on notify_rules for each row execute function preserve_audit();
create trigger notify_rules_keep before truncate on notify_rules for each statement execute function preserve_audit();
create trigger notify_history_locked before update or delete on notify_history for each row execute function preserve_audit();
create trigger notify_history_keep before truncate on notify_history for each statement execute function preserve_audit();
