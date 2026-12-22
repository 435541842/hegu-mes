create table pda_devices(
    code text primary key, name text not null, minimum int not null check(minimum>0),
    enrollment text unique, expires timestamptz, terminal uuid, proof text unique,
    version int, model text, last_seen timestamptz, last_login text,
    disabled boolean not null default false, revision int not null default 1,
    check(disabled or (proof is not null and terminal is not null and enrollment is null)
        or (proof is null and enrollment is not null and expires is not null))
);
create unique index pda_active on pda_devices(terminal) where not disabled;
create table pda_history(
    code text references pda_devices, revision int, actor text not null, home text not null,
    action text not null, reason text not null, minimum int not null, at timestamptz not null default now(),
    primary key(code,revision)
);
create trigger keep_pda before update or delete on pda_history for each row execute function preserve_audit();
create trigger keep_pda_history before truncate on pda_history for each statement execute function preserve_audit();
