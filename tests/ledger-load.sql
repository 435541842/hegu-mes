-- Run only in a disposable schema via LEDGER_LOAD=1 bash scripts/test.sh.
begin;
create schema :"ledger_schema";
set local search_path to :"ledger_schema";
set local mes.bulk_transfer='yes';
\ir ../src/Hegu.MES.Infrastructure/Persistence/schema.sql
\ir ../src/Hegu.MES.Infrastructure/Persistence/Migrations/0002_transfer_files.sql
\ir ../src/Hegu.MES.Infrastructure/Persistence/Migrations/0003_lot_ledger.sql
\ir ../src/Hegu.MES.Infrastructure/Persistence/Migrations/0004_supplier_returns.sql
\ir ../src/Hegu.MES.Infrastructure/Persistence/Migrations/0005_wip.sql
insert into materials(code,name,unit,kind,days) values('M','测试物料','袋','主料',365);
insert into lots(code,material,supplier,made,expires,received,qty,zone)
  values('LOAD','M','测试',current_date,current_date+365,100010,0,'原料库');
insert into products(code,name,bom) values('P','压测',array['M']);
insert into orders(code,line,product,plan) values('O',1,'P',100000);
insert into batches(code,wo,version,bom,rules,config) values('B','O',1,array['M'],'{}','{}');
insert into allocations(id,batch,lot,device,qty) values('A','B','LOAD','D01',10);
insert into events(id,action,actor,device,batch,lot,qty) values
 ('rc','receive','w','D01',null,'LOAD',100010),('is','issue','w','D01','B','LOAD',100010);
insert into events(id,action,actor,device,batch,lot,qty,at)
  select 'f'||n,'feed','w','D01','B','LOAD',1,now()+n*interval '1 millisecond'
  from generate_series(1,100000) n;
analyze events;
do $$
declare s record; started timestamptz := clock_timestamp();
begin
  select * into strict s from lot_balance('LOAD');
  if (s.recorded,s.warehouse,s.expected,s.line,s.consumed,s.linegap,s.grantgap)
     is distinct from (100010::numeric,0::numeric,0::numeric,10::numeric,100000::numeric,0::numeric,0::numeric) then
     raise exception 'incorrect ledger %',s;
  end if;
  raise notice '100000 feeds on one lot verified, summary elapsed %', clock_timestamp()-started;
end $$;
rollback;
