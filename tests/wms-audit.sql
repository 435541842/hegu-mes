begin;
set local search_path to :"schema";
do $test$
begin
 if current_schema !~ '^test_[0-9a-f]{32}$' or not exists(select 1 from storage_moves)
   then raise exception 'missing isolated warehouse fixture'; end if;
 if exists(select 1 from bin_usage where free<0 or not enabled and used>0)
    or exists(select 1 from storage_stock where staging<0) then raise exception 'inventory mismatch'; end if;
 begin
   delete from storage_moves;
   raise exception 'removed storage history';
 exception when insufficient_privilege then null; end;
 begin
   truncate storage_moves;
   raise exception 'truncated storage history';
 exception when insufficient_privilege then null; end;
end $test$;
rollback;
\echo WMS capacity, stock and immutable movements passed
