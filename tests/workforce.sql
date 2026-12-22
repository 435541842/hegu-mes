begin;
set local search_path to :"schema";
do $$ begin if current_schema !~ '^test_[0-9a-f]{32}$' then raise exception 'test schema only';end if;end $$;
insert into events(id,action,actor,device,batch,qty) values
 ('hr29-1','report','operator','D01','B-1',40),('hr29-2','report','operator','D01','B-1',60),
 ('hr29-3','report','operator','D01','B-1',20),('hr29-test','qSpec','qc','D01','B-1',0),
 ('hr29-fqc','qInspect','qc','D01','B-1',0);
insert into reports(id,batch,qty,confirmed,device,scrap_kg,loose_kg,occurred_at,voided)
 select id,batch,qty,true,device,1,0,shift_at(production_date(now())-3,false)+interval '2 hours',id='hr29-3'
 from events where id in ('hr29-1','hr29-2','hr29-3');
insert into q_specs values ('FQC','P001',1,true,10,1,'[]',0,'hr29-test');
insert into q_tasks(stage,target,item,version) values ('FQC','B-1','P001',1);
insert into q_results values ('hr29-fqc','FQC','B-1',1,'[]',1,true);
commit;
