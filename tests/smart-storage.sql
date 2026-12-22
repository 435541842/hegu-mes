begin;
set local search_path to :"schema";
do $$
declare t text;
begin
 if current_schema !~ '^test_[0-9a-f]{32}$' or exists(select 1 from wh_bins where available<0)
 then raise exception 'scope or capacity error'; end if;
 foreach t in array array['wh_rules','wh_tasks','wh_steps'] loop
   begin
    execute format('delete from %I',t);
    raise exception 'mutable or empty table %',t;
   exception when insufficient_privilege then null; end;
   begin
    execute case when t='wh_tasks' then 'truncate wh_tasks,wh_steps' else format('truncate %I',t) end;
    raise exception 'mutable table %',t;
   exception when insufficient_privilege then null; end;
 end loop;
end $$;
rollback;
\echo Smart storage audit passed
