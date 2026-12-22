create table ext_forms(
 code text primary key, revision int not null default 0, current_version int not null default 0,
 enabled boolean not null default false, draft jsonb, inherited int, editor text not null,
 changed timestamptz not null default now(), check(not enabled or current_version>0)
);
create table ext_versions(
 code text references ext_forms, version int not null, definition jsonb not null,
 inherited int, restored int, actor text not null, reason text not null,
 published timestamptz not null default clock_timestamp(), primary key(code,version)
);
create table ext_sequences(
 prefix text, period text, counter bigint not null, primary key(prefix,period)
);
create table ext_entries(
 id bigint generated always as identity primary key, request_id uuid not null unique,
 code text not null, version int not null, number text unique not null,
 actor text not null, reference text not null, payload jsonb not null,
 created timestamptz not null default clock_timestamp(),
 foreign key(code,version) references ext_versions
);
create index ext_entries_form on ext_entries(code,id desc);
create index ext_entries_actor on ext_entries(code,actor,id desc);
create trigger ext_history_guard before update or delete or truncate on ext_versions
 for each statement execute function audit_immutable();
create trigger ext_entry_guard before update or delete or truncate on ext_entries
 for each statement execute function audit_immutable();

