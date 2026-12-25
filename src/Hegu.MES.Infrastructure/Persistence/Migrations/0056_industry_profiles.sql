-- Each factory has its own search_path. The default food rules require no rewriting of production data.
create table industry_profiles (
    rehearsal boolean not null,
    revision integer not null check(revision>0),
    operation uuid not null unique,
    action text not null check(action in ('保存','恢复','发布','退回','撤销')),
    actor text not null,
    note text not null check(length(note) between 4 and 300),
    source_revision integer not null default 0 check(source_revision>=0 and source_revision<revision),
    profile jsonb not null check(jsonb_typeof(profile)='object'),
    snapshot jsonb not null check(jsonb_typeof(snapshot)='object'),
    release text not null,
    created timestamptz not null default clock_timestamp(),
    primary key(rehearsal,revision)
);
create index industry_published on industry_profiles(rehearsal,revision desc) where action='发布';
create trigger protect_industry_profile before update or delete on industry_profiles for each row execute function preserve_audit();
create trigger keep_industry_profile before truncate on industry_profiles for each statement execute function preserve_audit();
