-- Net consumption is the signed event ledger, including returns and reversals.
-- Check every required material in the batch snapshot and each upstream WIP batch.
create function missing_net_input(process_batch text) returns boolean language sql stable as $$
  with processes as materialized (
    select process_batch as code
    union
    select w.batch from input_tree(process_batch) t join wip_lots w on w.lot=t.lot
  )
  select exists(
    select 1 from processes p join batches b on b.code=p.code
    left join lateral unnest(b.bom) m(material) on true
    left join lateral (
      select l.material, sum(case when e.action='remainder' then -e.qty else e.qty end) net
      from events e join lots l on l.code=e.lot
      where e.batch=p.code and e.action in ('feed','sync','correct','reconcile','remainder','undoFeed')
      group by l.material
    ) u on u.material=m.material
    where coalesce(u.net,0)<=0
  )
$$;

-- A correction may reopen the batch. A grant issued before its first full
-- boundary must never inherit the time window of the reopened batch.
create table grant_cutoffs(
  grant_id text primary key references grants(id),
  batch text not null references batches(code),
  batch_version int not null,
  filled_at timestamptz,
  recorded_at timestamptz not null default clock_timestamp()
);
-- There is no reliable historical boundary for pre-upgrade active grants.
insert into grant_cutoffs(grant_id,batch,batch_version)
select g.id,b.code,b.version from grants g join allocations a on a.id=g.allocation
join batches b on b.code=a.batch where g.active and b.rules->>'strict'='true'
  and b.rules->>'mode'='数量';

create function record_quantity_cutoff() returns trigger language plpgsql as $$
declare boundary timestamptz := date_trunc('milliseconds',clock_timestamp());
begin
  if new.rules->>'strict'='true' and new.rules->>'mode'='数量'
     and new.qty >= (new.rules->>'limit')::numeric then
    insert into grant_cutoffs(grant_id,batch,batch_version,filled_at)
    select g.id,new.code,new.version,boundary
    from allocations a join grants g on g.allocation=a.id
    where a.batch=new.code and g.active
    on conflict(grant_id) do nothing;
  end if;
  return null;
end $$;
create trigger quantity_cutoff after update of qty on batches
  for each row when (new.qty>old.qty) execute function record_quantity_cutoff();
create trigger cutoff_readonly before update or delete on grant_cutoffs
  for each row execute function preserve_audit();
create trigger cutoff_keep before truncate on grant_cutoffs
  for each statement execute function preserve_audit();
create constraint trigger mes_version after insert on grant_cutoffs
  deferrable initially deferred for each row execute function touch_version();
