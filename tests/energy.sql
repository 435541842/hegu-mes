begin;
set local search_path to :"schema";
do $$ begin if current_schema !~ '^test_[0-9a-f]{32}$' then raise exception 'test only';end if;end $$;
insert into events(id,action,actor,device,batch,qty,at)
select 'energy-'||code,'report','operator','D01',code,qty,closed from batches where wo='MO-33';
insert into reports(id,batch,qty,confirmed,device,occurred_at)
select 'energy-'||code,code,qty,true,'D01',closed from batches where wo='MO-33';
insert into events(id,action,actor,device,batch,qty,at) values('ems-prior','report','operator','D01','CP-33-1',3,'2024-02-29 11:00+08');
insert into reports(id,batch,qty,confirmed,device,occurred_at) values('ems-prior','CP-33-1',3,true,'D01','2024-02-29 11:00+08');
commit;
