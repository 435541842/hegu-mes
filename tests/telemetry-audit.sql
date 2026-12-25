begin;
set local search_path to :"schema";
do $test$
declare tbl text;
begin
 if current_schema !~ '^test_[0-9a-f]{32}$' then raise exception 'isolated fixture required'; end if;
 foreach tbl in array array['io_samples','io_bindings','io_evidence'] loop
  begin
    execute format('delete from %I',tbl);
    raise exception 'missing fixture or writable %',tbl;
  exception when insufficient_privilege then null; end;
  begin
    -- Include FK dependents explicitly so PostgreSQL executes the protection triggers.
    execute format('truncate %I',tbl)||case tbl
      when 'io_bindings' then ', io_samples, weighings'
      when 'io_samples' then ', weighings'
      else '' end;
    raise exception 'truncate permitted %',tbl;
  exception when insufficient_privilege then null; end;
 end loop;
end $test$;
rollback;
\echo Telemetry bindings, samples and OEE evidence protected
