create table report_designs(
    id uuid primary key default gen_random_uuid(),
    login text not null, simulated boolean not null, role_key text not null, actor_version text not null,
    revision int not null default 1 check(revision>0),
    design jsonb not null, due timestamptz, issue text not null default '',
    updated timestamptz not null default now()
);
create unique index report_name on report_designs(login,simulated,lower(design->>'name'));
create index report_due on report_designs(due) where due is not null;
create table report_deliveries(
    id uuid primary key default gen_random_uuid(),
    report uuid not null references report_designs(id) on delete cascade,
    scheduled timestamptz not null, sent timestamptz not null default now(),
    audience text not null, snapshot jsonb not null, unique(report,scheduled)
);
create index report_retention on report_deliveries(sent);
