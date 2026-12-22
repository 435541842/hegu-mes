begin;
set local search_path to :"schema";
insert into orders(code,line,product,plan,day,state) values('SHIFT-TEST',7,'P003',100,'2024-02-29','已完工');
insert into batches(code,wo,version,bom,rules,config,state,qty,started,closed)
values('SHIFT-BOUNDARY','SHIFT-TEST',1,'{RM04}','{}','{}','已结批',63,'2024-02-29 06:00+08','2024-03-01 09:00+08');
insert into events(id,action,actor,device,batch,qty)
select 'edge-'||n,'report','operator','D01','SHIFT-BOUNDARY',n from unnest(array[1,2,4,8,16,32,64]) n;
insert into reports(id,batch,qty,confirmed,device,scrap_kg,loose_kg,occurred_at)
select 'edge-'||n,'SHIFT-BOUNDARY',n,n<>64,'D01',case when n<>4 then 0.1 end,0,t::timestamptz
from (values (1,'2024-02-29 07:59:59.999+08'),(2,'2024-02-29 08:00+08'),
             (4,'2024-02-29 19:59:59.999+08'),(8,'2024-02-29 20:00+08'),
             (16,'2024-03-01 07:59:59.999+08'),(32,'2024-03-01 08:00+08'),
             (64,'2024-03-01 00:00+08')) as samples(n,t);
commit;
