create table worker_pulse(
 id boolean primary key default true check (id),
 version text not null, seen timestamptz not null
);
create table launch_history(
 seq bigint generated always as identity primary key,
 operation uuid not null unique, release text not null, rehearsal boolean not null,
 item text not null, decision text not null check(decision in ('通过','整改','签核','撤回')),
 actor text not null, evidence text not null, previous bigint not null,
 snapshot jsonb not null, created timestamptz not null default clock_timestamp()
);
create index launch_recent on launch_history(release,rehearsal,seq desc);
create index launch_items on launch_history(release,rehearsal,item,seq desc);
create trigger protect_launch before update or delete on launch_history for each row execute function preserve_audit();
create trigger keep_launch before truncate on launch_history for each statement execute function preserve_audit();
create index launch_flow_po on wf_cases(reference,created desc) where reference<>'';
create index launch_erp_event on erp_messages(operation);
create index launch_pending_iqc on incoming_lots(lot) where verdict='待检';

