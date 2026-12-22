begin;
set local search_path to :"schema";
do $test$
declare tbl text;
begin
 if current_schema !~ '^test_[0-9a-f]{32}$' then raise exception 'isolated fixture required'; end if;
 foreach tbl in array array['q_specs','q_results'] loop
  begin
   execute format('delete from %I',tbl);
   raise exception 'missing fixture or writable %',tbl;
  exception when insufficient_privilege then null; end;
  begin
   if tbl='q_specs' then truncate q_specs,q_tasks,q_results,q_cases;
   else truncate q_results,q_cases; end if;
   raise exception 'truncate permitted %',tbl;
  exception when insufficient_privilege then null; end;
 end loop;

 if (select count(*) from q_samples)<>1 then raise exception 'missing sample'; end if;
 if exists(select 1 from q_results r left join q_cases c on c.observation=r.operation
           where r.passed<>(c.issue is null)) then raise exception 'nonconformance mismatch'; end if;
 -- The disposable schema is checked above. Move the single sample to its expiry boundary.
 update q_samples set due=(now() at time zone 'Asia/Shanghai')::date;
end $test$;
commit;
\echo QMS immutable standards, measurements and exception links verified
