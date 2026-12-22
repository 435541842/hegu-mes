-- Only the isolated test schema is in the search path. Roll back even if a guard fails.
begin;
set local search_path to :"schema";
do $test$
begin
 if current_schema !~ '^test_[0-9a-f]{32}$' or not exists(select 1 from replacements)
    then raise exception 'missing isolated receipt fixture'; end if;
 begin
   update supplier_returns set slip='changed' where id=(select id from supplier_returns limit 1);
   raise exception 'committed return updated';
 exception when insufficient_privilege then null; end;
 begin
   delete from replacements where id=(select id from replacements limit 1);
   raise exception 'committed receipt deleted';
 exception when insufficient_privilege then null; end;
 begin
   truncate replacements;
   raise exception 'receipt history truncated';
 exception when insufficient_privilege then null; end;
 if exists(select 1 from supplier_return_history where remaining<0)
    then raise exception 'excess delivery'; end if;
end $test$;
rollback;
\echo Supplier return and receipt history protected from change, deletion and truncation
