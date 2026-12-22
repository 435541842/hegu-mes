begin;
set local search_path to :"schema";
do $$ begin if current_schema !~ '^test_[0-9a-f]{32}$' then raise exception 'test schema only';end if;end $$;
insert into materials(code,name,unit,kind,days) values ('DX38','试验面粉','袋','主料',180);
insert into lots(code,material,supplier,made,expires,received,qty,zone)
 values ('DX38-A','DX38','测试',current_date-60,current_date+2,800,10,'原料库'),
        ('DX38-B','DX38','测试',current_date-60,current_date+100,400,400,'原料库');
update lots set frozen=true where code='DX38-B';
insert into events(id,action,actor,device,lot,qty,at)
 select 'dx38-'||i,'feed','operator','D01','DX38-A',35+5*i,shift_at(production_date(now())-56+i*7,true)
 from generate_series(0,7) i;
insert into repair_jobs(ticket,machine,description,reporter,status,created)
 select 'DX38-'||i,'OV-30','故障模拟','operator','待派工',shift_at(production_date(now())-56+i*7,true)
 from generate_series(0,7) i;
insert into batches(code,wo,version,bom,rules,config,qty,state,started,closed)
 select 'DX38-C',wo,version,bom,rules,config,1000,'已放行',shift_at(production_date(now())-4,false),shift_at(production_date(now())-3,false)
 from batches where code='B-1';
insert into cost_results(run,batch,wo,product,qty,closed,actual,standard,detail)
 select 'OV-COST',code,wo,product,1000,closed,15000,14500,'{}' from batches where code='DX38-C';
commit;
