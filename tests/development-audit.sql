begin;
set local search_path to :"schema";
do $test$
declare tbl text;
begin
 if current_schema !~ '^test_[0-9a-f]{32}$' then raise exception 'isolated fixture required'; end if;
 foreach tbl in array array['plm_facts','plm_designs','plm_steps'] loop
  begin
   execute format('delete from %I',tbl);
   raise exception 'missing fixture or writable %',tbl;
  exception when insufficient_privilege then null; end;
  begin
   if tbl='plm_designs' then truncate plm_designs,plm_steps;
   else execute format('truncate %I',tbl); end if;
   raise exception 'truncate permitted %',tbl;
  exception when insufficient_privilege then null; end;
 end loop;
 if exists(select 1 from plm_catalog where status='生效' group by product having count(*)>1)
   then raise exception 'multiple active recipes'; end if;
 if exists(select 1 from batches b left join plm_designs d on d.product=b.product
     and d.version=(b.rules->>'plmVersion')::int where b.rules ? 'plmVersion'
      and (d.operation is null or b.rules->>'packRevision' is distinct from d.packaging
      or b.rules->'allergens' is distinct from d.estimate->'allergens'))
   then raise exception 'batch snapshot mismatch'; end if;
end $test$;
rollback;
\echo PLM immutable inputs, state history and batch snapshot consistency passed
