-- Use an isolated schema inside a rolled-back transaction. Never change the application tables.
begin;
create schema :"upgrade";
set local search_path to :"upgrade";
\ir ../src/Hegu.MES.Infrastructure/Persistence/schema.sql
alter table reports alter column occurred_at drop not null;
insert into products(code,name,bom) values('X','升级测试','{}');
insert into orders(code,line,product,plan) values('old',1,'X',5);
insert into batches(code,wo,version,bom,rules,config,qty) values('batch','old',1,'{}','{}','{}',5);
insert into events(id,action,actor,device,batch,qty,at) values('legacy','report','operator','D01','batch',5,'2024-10-10 07:59:00+08');
insert into reports(id,batch,qty,confirmed,device,occurred_at) values('legacy','batch',5,true,'D01',null);
set constraints all immediate;
set constraints all deferred;
\ir ../src/Hegu.MES.Infrastructure/Persistence/schema.sql
\ir ../src/Hegu.MES.Infrastructure/Persistence/schema.sql
do $$
begin
 if not exists(select 1 from reports r join events e using(id)
   where r.id='legacy' and r.occurred_at=e.at and r.qty=5 and r.confirmed) then
   raise exception 'legacy report backfill failed';
 end if;
end $$;
insert into shift_schedules(effective,morning,evening,edited_by) values ('2030-07-02','06:10','17:45','admin');
insert into batches(code,wo,version,bom,rules,config,started,state)
values ('night','old',1,'{}','{"mode":"班次"}','{}','2030-07-02 06:09:59+08','已结批'),
       ('morning','old',1,'{}','{"mode":"班次"}','{}','2030-07-02 06:10+08','已结批');
do $test$
begin
 if production_date('2030-07-02 06:09:59+08')<>'2030-07-01'::date or production_date('2030-07-02 06:10+08')<>'2030-07-02'::date
    or (select due from batches where code='night') is distinct from '2030-07-02 06:10+08'::timestamptz
    or (select due from batches where code='morning') is distinct from '2030-07-02 17:45+08'::timestamptz then
    raise exception 'schedule transition failed';
 end if;
end $test$;
rollback;
\echo Existing report backfill and repeated migration passed
