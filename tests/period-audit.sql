begin;
set local search_path to :"schema";
do $$
declare t text;
begin
 if current_schema !~ '^test_[0-9a-f]{32}$' then raise exception 'test only';end if;
 foreach t in array array['cost_pools','cost_journal','cost_results'] loop
  begin
   execute format('delete from %I',t);
   raise exception 'mutable or empty table %',t;
  exception when insufficient_privilege then null; end;
  begin
   execute format('truncate %I',t);
   raise exception 'mutable table %',t;
  exception when insufficient_privilege then null; end;
 end loop;
end $$;
rollback;
\echo Cost pools, journals and batch snapshots immutable
