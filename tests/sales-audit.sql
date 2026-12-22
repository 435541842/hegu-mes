begin;
set local search_path to :"schema";
do $test$
declare tbl text;
begin
 if current_schema !~ '^test_[0-9a-f]{32}$' or not exists(select 1 from collections)
   then raise exception 'missing isolated sales fixture'; end if;
 foreach tbl in array array['selling_prices','sale_terms','sale_dispatch','sale_returns','collections'] loop
   begin
     execute format('delete from %I',tbl);
     raise exception 'unprotected or empty %',tbl;
   exception when insufficient_privilege then null; end;
 end loop;
 begin
   update collections set amount=9;
   raise exception 'collection updated';
 exception when insufficient_privilege then null; end;
 begin
   truncate collections;
   raise exception 'collections truncated';
 exception when insufficient_privilege then null; end;
 -- Simulate the due date and first overdue day, only in the rolled-back fixture.
 update shipments set at=current_date-11 where id in (select shipment from sale_dispatch);
 if not exists(select 1 from sale_totals where overdue=1 and balance>0)
   or not exists(select 1 from customer_risk where late=outstanding and late>0)
   then raise exception 'late balance missing'; end if;
 update shipments set at=current_date-10 where id in (select shipment from sale_dispatch);
 if exists(select 1 from customer_risk where late>0)
   then raise exception 'due today marked overdue'; end if;
end $test$;
rollback;
\echo Sales audit and credit aging boundaries passed
