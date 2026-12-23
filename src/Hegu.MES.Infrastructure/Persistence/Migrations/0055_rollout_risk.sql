-- One cycle per activation. A change of handler does not restart escalation.
create table rollout_incidents(
 alert bigint not null, event int not null, pilot bigint not null references launch_history(seq),
 wave int not null check(wave>0), line int not null check(line>0), kind text not null,
 operator_login text not null, approver text not null, raised timestamptz not null,
 primary key(alert,event), foreign key(alert,event) references ops_alert_events(alert,revision)
);
create index rollout_by_pilot on rollout_incidents(pilot,alert desc,event desc);
create table rollout_notices(
 id uuid primary key default gen_random_uuid(), alert bigint not null, event int not null,
 stage int not null check(stage between 0 and 2), recipient text not null, stamp text not null,
 fallback boolean not null, created timestamptz not null default clock_timestamp(),
 unique(alert,event,stage,recipient), foreign key(alert,event) references rollout_incidents(alert,event)
);
create index rollout_by_recipient on rollout_notices(recipient,stamp,created desc);
create trigger keep_rollout_incident before update or delete on rollout_incidents for each row execute function preserve_audit();
create trigger no_clear_rollout_incident before truncate on rollout_incidents for each statement execute function preserve_audit();
create trigger keep_rollout_notice before update or delete on rollout_notices for each row execute function preserve_audit();
create trigger no_clear_rollout_notice before truncate on rollout_notices for each statement execute function preserve_audit();

-- Only notifications for the current activation can be sent after recovery and relapse.
create or replace function notice_event_live(a ops_alerts, event_no int) returns boolean
language sql stable as $$
 select case
   when a.active and a.code like 'rollout-%' then event_no=(
     select max(event) from rollout_incidents where alert=a.id)
   when a.active and (a.code like 'stop-%' or a.code like 'linecase-%' or a.code like 'andon-%') then event_no=1
   else a.revision=event_no end
$$;
