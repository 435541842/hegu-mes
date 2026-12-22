-- The original singleton retains the factory epoch and the bulk-import vector.
-- Ordinary writers share only one of 32 rows per transaction, regardless of
-- how many distinct source tables their deferred triggers invalidate.
create table workspace_revisions(
    slot smallint primary key check (slot between 0 and 31),
    revisions jsonb not null default '{}'
) with (fillfactor=60, autovacuum_vacuum_scale_factor=0, autovacuum_vacuum_threshold=128);
insert into workspace_revisions(slot) select generate_series(0,31);

create or replace function touch_version() returns trigger language plpgsql as $$
declare
    source text := tg_table_name;
    marker text;
    affected integer;
    bucket smallint := mod(pg_current_xact_id()::text::bigint,32);
begin
    if tg_table_name='users' and tg_op='UPDATE' then
        if new.revision=old.revision then return null; end if;
    end if;
    -- Quantity changes cannot change which batch a pinned grant belongs to.
    if tg_table_name='allocations' and tg_op='UPDATE' then
        if (new.id,new.batch,new.device,new.lot) is not distinct from
           (old.id,old.batch,old.device,old.lot) then source := 'allocation_balance'; end if;
    end if;
    marker := 'mes.changed_' || tg_relid || '_' || source;
    if current_setting(marker,true)='yes' then return null; end if;
    perform set_config(marker,'yes',true);
    execute format('update %I.workspace_revisions set revisions=revisions || jsonb_build_object($1,gen_random_uuid()) where slot=$2',tg_table_schema)
        using source,bucket;
    get diagnostics affected = row_count;
    if affected <> 1 then raise exception 'workspace revision slot unavailable'; end if;
    perform pg_notify('hegu_change',tg_table_schema);
    return null;
end $$;

-- Include every committed token, not max(xid). Transactions may commit out of order.
create view workspace_versions as
select s.epoch,(
    select coalesce(jsonb_object_agg(source,stamp),'{}'::jsonb) from (
        select item.key source, string_agg(item.value,',' order by v.slot) stamp
        from (select slot,revisions from workspace_revisions union all select -1,s.versions) v
        cross join lateral jsonb_each_text(v.revisions) item
        group by item.key
    ) changes
) versions
from sync_version s where s.singleton;

create index events_action_cursor on events(action,at desc,id desc);
create index inspection_passed_evidence on inspections(batch,kind,at desc,id desc)
    where passed and photo is not null;
