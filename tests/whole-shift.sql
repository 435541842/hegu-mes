begin;
set local search_path to :"schema";
insert into orders(code,line,product,plan,day,state)
select 'NIGHT-WO-'||n,n,'P001',48,'2025-01-02','已完工' from generate_series(1,15) n;
insert into batches(code,wo,version,bom,rules,config,state,qty,started,closed)
select 'NIGHT-B-'||n,'NIGHT-WO-'||n,1,'{RM01}','{}','{}','已结批',48,'2025-01-02 20:00+08','2025-01-03 08:00+08' from generate_series(1,15) n;
insert into events(id,action,actor,device,batch,qty,at)
select 'night-report-'||n||'-'||m,'report','operator','D01','NIGHT-B-'||n,1,
       timestamptz '2025-01-02 20:00+08'+m*interval '15 minutes'
from generate_series(1,15) n cross join generate_series(0,47) m;
insert into reports(id,batch,qty,confirmed,device,scrap_kg,loose_kg,occurred_at)
select id,batch,qty,true,device,0,0,at from events where id like 'night-report-%';
commit;
