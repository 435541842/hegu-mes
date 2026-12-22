begin;
set local search_path to :"schema";
do $$
declare t text;
begin
 if current_schema !~ '^test_[0-9a-f]{32}$' then raise exception 'test only';end if;
 foreach t in array array['energy_meters','energy_rates','energy_samples'] loop
  begin
   execute format('delete from %I',t);
   raise exception 'mutable or empty table %',t;
  exception when insufficient_privilege then null; end;
  begin
   if t='energy_meters' then
     execute 'truncate energy_meters,energy_samples';
   else
     execute format('truncate %I',t);
   end if;
   raise exception 'mutable table %',t;
  exception when insufficient_privilege then null; end;
 end loop;
end $$;
rollback;
\echo Meters, rates and original samples immutable
