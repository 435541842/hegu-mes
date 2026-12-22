-- A row is either an individual override plus saved searches or a position default.
-- Clearing an override retains the revision, so stale clients cannot recreate it.
create table desk_settings(
    owner text primary key,
    revision int not null check(revision>0),
    layout jsonb check(jsonb_typeof(layout)='object'),
    views jsonb not null check(jsonb_typeof(views)='array' and jsonb_array_length(views)<=12),
    changed_by text not null, updated timestamptz not null default now()
);
create index if not exists batches_lookup_started on batches(started desc,code desc);
create index if not exists purchase_lookup_due on purchase_orders(due desc,code desc);
