-- One live stop per source lot. Capture the allocation, device and shift as issued.
create table stop_orders(
 id bigint generated always as identity primary key, lot text not null references lots(code),
 actor text not null, reason text not null, issued timestamptz not null default clock_timestamp(),
 due timestamptz not null, revision int not null default 1,
 applicant text, released timestamptz, reviewer text,
 check((released is null)=(reviewer is null)), check(reviewer is null or (applicant is not null and reviewer<>applicant))
);
create unique index stop_live on stop_orders(lot) where released is null;
create index stop_deadline on stop_orders(due) where released is null;
create table stop_tasks(
 id bigint generated always as identity primary key, ticket bigint not null references stop_orders,
 allocation text not null, batch text not null, line int not null, station text not null,
 device text not null, material_lot text not null, owner_login text not null,
 reserved_ids text[] not null, signed_by text, signed_at timestamptz,
 unique(ticket,allocation), check((signed_by is null)=(signed_at is null))
);
create index stop_unsigned on stop_tasks(ticket,line) where signed_at is null;
create table stop_events(
 seq bigint generated always as identity primary key, ticket bigint not null references stop_orders,
 task bigint references stop_tasks, action text not null, actor text not null, note text not null,
 operation text unique, fingerprint text, revision int not null,
 created timestamptz not null default clock_timestamp(),
 shift text not null default (production_date(now())::text || case when now()>=shift_at(production_date(now()),true) then ' 夜班' else ' 白班' end)
);
create index stop_history on stop_events(ticket,seq desc);
create unique index stop_overdue on stop_events(ticket) where action='签收超时';
create trigger stop_event_protect before update or delete on stop_events for each row execute function preserve_audit();
create trigger stop_event_keep before truncate on stop_events for each statement execute function preserve_audit();

create function require_stop_review() returns trigger language plpgsql as $$
begin
 if exists(select from stop_orders where lot=old.code and released is null) then
  raise exception '现场冻结未完成复核' using errcode='23514';
 end if;
 return new;
end $$;
create trigger protect_stop before update of frozen on lots for each row
 when(old.frozen and not new.frozen) execute function require_stop_review();

-- Small transactional outbox. A very late signature may arrive before the
-- first scan. Retain that transition without scanning years of closed tickets.
create table stop_signals(ticket bigint primary key references stop_orders);

create view stop_progress as
 select s.*,c.targets,c.pending,c.unsettled,
   exists(select from stop_events e where e.ticket=s.id and e.action='签收超时') escalated
 from stop_orders s cross join lateral (
  select count(*) targets,count(*) filter(where t.signed_at is null) pending,
   count(*) filter(where exists(select from grants g where g.id=any(t.reserved_ids) and g.active)) unsettled
  from stop_tasks t where t.ticket=s.id
 ) c;

-- Keep first-trigger deadlines through operations ownership/state changes.
create function notice_event_live(a ops_alerts, event_no int) returns boolean
language sql stable as $$
 select case when a.active and a.code like 'stop-%' then event_no=1
   else a.revision=event_no end
$$;
