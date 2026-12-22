-- Keep the source document authoritative. No titles, payloads or privileges in receipts.
create table message_receipts(
    login text not null,
    simulated boolean not null,
    token text not null check(length(token)=64),
    seen_at timestamptz not null default now(),
    primary key(login,simulated,token)
);
