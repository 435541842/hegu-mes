create table auto_plans(
 code text not null, version int not null, spec jsonb not null,
 publisher text not null, actor_version text not null, note text not null,
 created timestamptz not null default clock_timestamp(), primary key(code,version)
);
create table auto_flows(
 code text primary key, version int not null, revision int not null, enabled boolean not null,
 form text references ext_forms, due timestamptz,
 foreign key(code,version) references auto_plans
);
create unique index auto_binding on auto_flows(form) where enabled;
create index auto_timer on auto_flows(due) where enabled and due is not null;
create table auto_runs(
 id bigint generated always as identity primary key, code text not null,version int not null,
 event text not null, number text unique references ext_entries(number), actor text not null, actor_version text not null,
 matched boolean not null, ticket text unique references wf_cases, step int not null default 0,
 state text not null check(state in ('待审批','待执行','等待中','重试中','已完成','已驳回','已撤销','失败','已终止')),
 due timestamptz, failures int not null default 0, revision int not null default 1,
 created timestamptz not null default clock_timestamp(),changed timestamptz not null default clock_timestamp(),
 unique(code,event), foreign key(code,version) references auto_plans
);
create index auto_due on auto_runs(due,id) where due is not null;
create index auto_history on auto_runs(code,id desc);
create index auto_state on auto_runs(state,id desc);
create table auto_logs(
 id bigint generated always as identity primary key, run bigint not null references auto_runs,
 step int not null, actor text not null, detail text not null, at timestamptz not null default clock_timestamp()
);
create index auto_logs_run on auto_logs(run,id);
create table auto_notices(
 run bigint references auto_runs, step int, recipient text not null, actor_version text not null,
 body text not null, urgent boolean not null, created timestamptz not null default clock_timestamp(),
 primary key(run,step,recipient)
);
create index auto_personal on auto_notices(recipient,created desc);
do $$
declare t text;
begin
 foreach t in array array['auto_plans','auto_logs','auto_notices'] loop
  execute format('create trigger auto_protect before update or delete or truncate on %I for each statement execute function audit_immutable()',t);
 end loop;
end $$;

