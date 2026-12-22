-- One current case per signal per factory schema and operating mode.
create table ops_alerts(
 id bigint generated always as identity primary key, rehearsal boolean not null,
 code text not null, title text not null, severity text not null check(severity in ('严重','关注')),
 release text not null, state text not null check(state in ('待认领','处理中','待复核','已关闭')),
 owner text not null default '', active boolean not null, detail text not null,
 started timestamptz not null default clock_timestamp(), changed timestamptz not null default clock_timestamp(),
 recovered timestamptz, closed timestamptz, hold_until timestamptz,
 revision integer not null default 1 check(revision>0),
 check((state='待认领')=(owner='')), check((state='已关闭')=(closed is not null)),
 check(active=(recovered is null)), check(state<>'已关闭' or not active)
);
create unique index one_open_ops_alert on ops_alerts(rehearsal,code) where state<>'已关闭';
create index ops_alerts_list on ops_alerts(rehearsal,state,id desc);
create index ops_alerts_recent on ops_alerts(rehearsal,id desc);
create table ops_alert_events(
 alert bigint not null references ops_alerts, revision int not null,
 operation uuid unique, action text not null, actor text not null, owner text not null,
 state text not null, active boolean not null, detail text not null, note text not null,
 created timestamptz not null default clock_timestamp(), primary key(alert,revision)
);
create trigger ops_event_protect before update or delete on ops_alert_events for each row execute function preserve_audit();
create trigger ops_event_keep before truncate on ops_alert_events for each statement execute function preserve_audit();
