begin;
set local search_path to :"schema";
do $$ begin if current_schema !~ '^test_[0-9a-f]{32}$' then raise exception 'test only';end if;end $$;
insert into materials(code,name,unit,kind,days,kg) values('F33','燕麦粉','kg','主料',90,1),('PK33','封装袋','个','包材',365,null);
insert into lots(code,material,supplier,made,expires,received,qty,zone,received_at)
select code,code,'演练供应商','2024-01-01','2025-01-01',100,68,case when code='F33' then '原料库' else '包材库' end,'2024-01-01 10:00+08'
from materials where code in ('F33','PK33');
insert into orders(code,line,product,plan,day,state) values('MO-33',1,'P001',30,'2024-03-01','已完工'),('MO-34',1,'P001',1,'2024-04-01','已完工');
insert into batches(code,wo,version,bom,rules,config,state,qty,started,closed)
select 'CP-33-'||n,case when n=3 then 'MO-34' else 'MO-33' end,n,array['F33','PK33'],
 '{"rates":{"F33":1,"PK33":1},"caseKg":0.9}'::jsonb,'{}','已结批',q,t::timestamptz-duration*interval '1 hour',t::timestamptz
from (values(1,10,'2024-03-12 10:00+08',2),(2,20,'2024-03-31 23:59+08',1),(3,1,'2024-04-01 00:00+08',1)) x(n,q,t,duration);
insert into events(id,action,actor,device,batch,lot,qty,at)
select b.code||'-'||m.code,'feed','operator','D01',b.code,m.code,b.qty+case when m.code='PK33' and b.code='CP-33-1' then 1 else 0 end,b.started+interval '1 minute'
from batches b cross join materials m where b.wo in ('MO-33','MO-34') and m.code in ('F33','PK33');
insert into customers(name,contact,phone,address,credit,days,enabled,revision,editor,note)
 values ('核算门店','客户甲','000','测试',10000,30,true,1,'admin','成本验收');
insert into selling_prices(customer,product,version,price,valid,actor,note)
 values ('核算门店','P001',1,10,'2024-03-01','admin','验收');
insert into sales_orders(code,customer,product,qty,due) values ('SO-33','核算门店','P001',30,'2024-04-10');
insert into sale_terms(sale,customer,product,version,days,actor,note) values ('SO-33','核算门店','P001',1,30,'admin','测试');
insert into events(id,action,actor,device,batch,qty,at)
 select 'sale-'||code,'ship','warehouse','D01',code,qty,'2024-04-05 12:00+08' from batches where wo='MO-33';
insert into shipments(id,batch,customer,qty,slip,at)
 select 'sale-'||code,code,'核算门店',qty,'slip-'||code,'2024-04-05 12:00+08' from batches where wo='MO-33';
insert into sale_dispatch(shipment,sale) select 'sale-'||code,'SO-33' from batches where wo='MO-33';

insert into materials(code,name,unit,kind,days,kg) values ('WP33','燕麦预拌粉','袋','半成品',90,1);
insert into orders(code,line,product,plan,day,state) values('W33',1,'P001',2,'2024-05-01','已完工'),('W34',1,'P001',2,'2024-06-01','已完工');
insert into batches(code,wo,version,bom,rules,config,state,qty,started,closed) values
 ('WIP33','W33',1,'{F33}','{"wipMaterial":"WP33","rates":{"F33":1}}','{}','已结批',2,'2024-05-01 09:00+08','2024-05-01 10:00+08'),
 ('FIN33','W34',1,'{WP33}','{"rates":{"WP33":1}}','{}','已结批',2,'2024-06-01 09:00+08','2024-06-01 10:00+08');
insert into lots(code,material,supplier,made,expires,received,qty,zone,received_at)
 values('WL33','WP33','自制','2024-05-01','2024-06-30',2,0,'原料库','2024-05-01 10:30+08');
insert into events(id,action,actor,device,batch,lot,qty,at) values
 ('IN33','feed','operator','D01','WIP33','F33',2,'2024-05-01 09:30+08'),
 ('ST33','stageWip','operator','D01','WIP33','WL33',2,'2024-05-01 10:30+08'),
 ('OUT33','feed','operator','D01','FIN33','WL33',2,'2024-06-01 09:30+08');
insert into wip_lots values('WIP33','WL33','ST33');
commit;
