-- Each factory owns its policy, factors and short-lived OIDC login tickets.
create table identity_policy (
  id int primary key check (id=1),
  admin_required boolean not null default false,
  remote_required boolean not null default false,
  idle_minutes integer not null default 0 check(idle_minutes=0 or idle_minutes between 5 and 600),
  revision int not null default 1
);
insert into identity_policy(id) values(1);
create table identity_factors (
  login text primary key references users(login),
  protected_key text,
  last_step bigint not null default -1,
  pending_key text, pending_sid uuid, pending_until timestamptz,
  attempts integer not null default 0,
  retry_after timestamptz,
  enrolled timestamptz
);
alter table access_sessions
  add column factor_verified boolean not null default false,
  add column method text not null default 'password',
  add column step_until timestamptz;
create table identity_tickets (
  digest text primary key, login text not null references users(login),
  revision int not null, onsite boolean not null, expires timestamptz not null
);
create index identity_tickets_expiry on identity_tickets(expires);

create view identity_active_sessions as
  select s.* from access_sessions s
  where ended is null and expires>clock_timestamp()
    and (select idle_minutes=0 or seen>clock_timestamp()-idle_minutes*interval '1 minute' from identity_policy);
