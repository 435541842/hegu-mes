begin;
set local search_path to :"schema";
do $test$
begin
 if not exists(select 1 from access_log) or not exists(select 1 from events) then raise exception 'missing audit fixtures'; end if;
 begin
   update events set note='changed' where id=(select id from events limit 1);
   raise exception 'event update unexpectedly allowed';
 exception when insufficient_privilege then null; end;
 begin
   delete from access_log where id=(select id from access_log limit 1);
   raise exception 'access deletion unexpectedly allowed';
 exception when insufficient_privilege then null; end;
 begin
   truncate access_log;
   raise exception 'access truncation unexpectedly allowed';
 exception when insufficient_privilege then null; end;
end $test$;
rollback;
\echo Committed audit rows protected from update, delete and truncate
