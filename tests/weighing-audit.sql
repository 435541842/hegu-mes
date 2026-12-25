begin;
set local search_path to :"schema";
do $test$
declare tbl text;
begin
 if current_schema !~ '^test_[0-9a-f]{32}$' then raise exception 'isolated fixture required'; end if;
 if (select count(*) from weighings)<>2 or (select count(*) from weighings where sample is not null)<>1
    or (select count(*) from measure_policies)<>2 then raise exception 'unexpected weighing evidence'; end if;
 foreach tbl in array array['measure_policies','weighings'] loop
  begin
    execute format('update %I set material=material',tbl);
    raise exception 'update permitted %',tbl;
  exception when insufficient_privilege then null; end;
  begin
    execute format('delete from %I',tbl);
    raise exception 'delete permitted %',tbl;
  exception when insufficient_privilege then null; end;
  begin
    execute format('truncate %I',tbl);
    raise exception 'truncate permitted %',tbl;
  exception when insufficient_privilege then null; end;
 end loop;
end $test$;
rollback;
\echo Weighing policies, manual entries and scale samples protected
