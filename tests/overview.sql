begin;
set local search_path to :"schema";
do $$ begin if current_schema !~ '^test_[0-9a-f]{32}$' then raise exception 'test schema only';end if;end $$;
insert into events(id,action,actor,device,batch,qty)
select 'op30-'||i,'report','operator','D01','B-1',n
from unnest(array[880,1230,1080,1490,1320,1600,1100,210,980,5,5,5,5,5]) with ordinality t(n,i);
insert into reports(id,batch,qty,confirmed,device,scrap_kg,loose_kg,occurred_at,voided)
select id,batch,qty,id<>'op30-8',device,case when id<>'op30-6' then 2 end,0,
 shift_at(production_date(now())-case when id in ('op30-8','op30-9') then 3 else 8-right(id,1)::int end,false),id='op30-9'
 from events where id ~ '^op30-[1-9]$';
insert into inspections(id,batch,kind,passed,note,at) values
 ('op30-10','B-1','巡检',false,'隔离',shift_at(production_date(now())-3,true)),
 ('op30-11','B-1','巡检',true,'复核',shift_at(production_date(now())-3,true)+interval '1 hour');
insert into machines values ('OV-30','封口机',1,'X','测试','箱',2,1,3,current_date,current_date,'检查','手工','',true,1);
insert into machine_stops(code,machine,reason,started,ended,opened,closed)
 select 'OV-1','OV-30','检修',b-interval '30 minutes',b+interval '45 minutes','op30-12','op30-13'
 from (select shift_at(production_date(now())-3,false) b) x;
insert into shipments(id,batch,customer,qty,slip,at)
 values ('op30-14','B-1','模拟客户',800,'OV-SHIP',shift_at(production_date(now())-3,true));
insert into customers(name,contact,phone,address,credit,days,enabled,revision,editor,note)
 values ('模拟客户','客户甲','000','测试地址',100000,30,true,1,'admin','模拟');
insert into selling_prices(customer,product,version,price,valid,actor,note)
 values ('模拟客户','P001',1,25,current_date-30,'admin','模拟');
insert into sales_orders(code,customer,product,qty,due)
 values ('OV-SO','模拟客户','P001',800,current_date);
insert into sale_terms(sale,customer,product,version,days,actor,note)
 values ('OV-SO','模拟客户','P001',1,30,'admin','模拟');
insert into sale_dispatch(shipment,sale) values ('op30-14','OV-SO');
insert into sale_returns(code,shipment,kind,qty,reference,actor,note)
 values ('OV-RET','op30-14','退货',32,'OV-R1','admin','退货核对');
insert into cost_runs(code,actor,note) values ('OV-COST','admin','模拟');
insert into cost_results(run,batch,wo,product,qty,closed,actual,standard,detail)
 select 'OV-COST',code,wo,product,1000,now(),15000,14500,'{}' from batches where code='B-1';
commit;
