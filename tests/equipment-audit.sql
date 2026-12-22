begin;
set local search_path to :"schema";
do $test$
declare tbl text;
begin
 if current_schema !~ '^test_[0-9a-f]{32}$' then raise exception 'isolated fixture required'; end if;
 foreach tbl in array array['machine_log','machine_shifts','spare_ledger'] loop
  begin
   execute format('delete from %I',tbl);
   raise exception 'missing fixture or writable %',tbl;
  exception when insufficient_privilege then null; end;
  begin
   execute format('truncate %I',tbl)||case when tbl='machine_shifts' then ', io_evidence' else '' end;
   raise exception 'truncate permitted %',tbl;
  exception when insufficient_privilege then null; end;
 end loop;
 if exists(select 1 from spare_parts p where balance<>coalesce((select sum(case when kind='领用' then -amount else amount end)
   from spare_ledger where part=p.code),0)) then raise exception 'spare balance mismatch'; end if;
end $test$;
rollback;
\echo Equipment journals immutable and spare balances verified
