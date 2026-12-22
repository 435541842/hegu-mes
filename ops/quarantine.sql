\set ON_ERROR_STOP on
-- On a newly restored database only, before any MES API or Worker starts.
begin;
set local lock_timeout='5s';
set local statement_timeout='120s';
do $fence$
declare p record; mismatch boolean; affected int;
begin
 if current_database() !~ '^mes_restore_[0-9]{14}_[0-9a-f]{8}$' or pg_is_in_recovery() then
    raise exception '仅可隔离独立恢复库';
 end if;
 if not exists(select from public.group_nodes where space='public' and code='MAIN') then
    raise exception '缺少主厂登记';
 end if;
 for p in select code,space from public.group_nodes where space is not null order by code loop
   if p.space <> 'public' and p.space !~ '^plant_[a-f0-9]{32}$' then raise exception '无效工厂'; end if;
   perform set_config('search_path',quote_ident(p.space),true);
   execute format('select not exists(select from %1$I.group_identity where site=$1)
      or exists(select from %1$I.allocations a left join
        (select allocation,sum(qty) n from %1$I.grants where active group by allocation) g
         on g.allocation=a.id where a.reserved<>coalesce(g.n,0) or a.qty<a.reserved)
      or exists(select from %1$I.batches b left join
        (select batch,sum(qty) n from %1$I.shipments group by batch) s
         on s.batch=b.code where b.shipped<>coalesce(s.n,0))',p.space)
      into mismatch using p.code;
   if mismatch then raise exception '工厂 % 库存、授权或出库核对失败',p.code;end if;
   execute format('update %I.access_sessions set ended=clock_timestamp() where ended is null',p.space);
   execute format('delete from %I.identity_tickets',p.space);
   execute format('update %I.identity_factors set pending_sid=null,pending_key=null,pending_until=null where pending_sid is not null',p.space);
   execute format('update %I.grants set blocked=true where active and not blocked',p.space);
   get diagnostics affected=row_count;
   raise notice '工厂 % 新隔离离线授权 % 条，保留预留量，等待原设备及主管核账',p.code,affected;
 end loop;
end $fence$;
commit;
