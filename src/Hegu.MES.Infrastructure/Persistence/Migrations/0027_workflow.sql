create table wf_templates(
 kind text not null, version int not null, enabled boolean not null, branches jsonb not null,
 actor text not null,note text not null,created timestamptz not null default clock_timestamp(),
 primary key(kind,version)
);
create view wf_current as select distinct on(kind) * from wf_templates order by kind,version desc;
create table wf_cases(
 ticket text primary key, kind text not null, version int not null, requester text not null,
 title text not null, amount numeric not null check(amount>=0), reference text not null,
 payload jsonb not null,route jsonb not null, step int not null default 0, revision int not null default 1,
 status text not null default '待审批' check(status in ('待审批','已批准','已驳回','已撤销')),
 created timestamptz not null default clock_timestamp(),changed timestamptz not null default clock_timestamp(),
 due timestamptz not null, reminded timestamptz, foreign key(kind,version) references wf_templates
);
create unique index wf_po on wf_cases(reference) where kind='采购';
create unique index wf_ap on wf_cases(reference) where kind in ('付款','退款') and status='待审批';
create unique index wf_ref on wf_cases(kind,lower(payload->>'reference')) where kind in ('付款','退款') and status='待审批';
create index wf_deadline on wf_cases(due) where status='待审批';
create index wf_owner on wf_cases(requester,created desc);
create table wf_tasks(
 ticket text references wf_cases, step int not null,owner text not null,assignee text not null,
 voted boolean not null default false,primary key(ticket,owner),unique(ticket,assignee)
);
create index wf_pending on wf_tasks(assignee,ticket) where not voted;
create table wf_history(
 seq bigint generated always as identity primary key,ticket text not null references wf_cases,
 operation text not null unique,step int not null,actor text not null,decision text not null,note text not null,
 owner text not null,target text not null,created timestamptz not null default clock_timestamp()
);
create index wf_trace on wf_history(ticket,seq desc);
create table wf_commands(id uuid primary key,actor text not null,digest text not null,result jsonb not null);
do $$
declare tbl text;
begin
 foreach tbl in array array['wf_templates','wf_history','wf_commands'] loop
  execute format('create trigger protect_workflow before update or delete on %I for each row execute function preserve_audit()',tbl);
  execute format('create trigger keep_workflow before truncate on %I for each statement execute function preserve_audit()',tbl);
 end loop;
end $$;

