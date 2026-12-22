-- Capture requirements on admission. Published revisions and observations are append-only.
create table q_specs(
 stage text check(stage in ('IQC','IPQC','FQC')), item text, version int check(version>0),
 enabled boolean not null, samples int not null check(samples between 1 and 50),
 accept int not null check(accept>=0 and accept<samples), tests jsonb not null,
 retention int not null check(retention between 0 and 3650),
 operation text unique not null references events, primary key(stage,item,version)
);
create view q_current as select distinct on(stage,item) * from q_specs order by stage,item,version desc;
create table q_tasks(
 stage text, target text, item text not null, version int not null, revision int not null default 1,
 status text not null default '待检', created timestamptz not null default now(),
 primary key(stage,target), foreign key(stage,item,version) references q_specs
);
create index q_tasks_subject on q_tasks(target,stage);
create index q_tasks_queue on q_tasks(status,created desc);
create function assign_q_tests() returns trigger language plpgsql as $$
begin
 if tg_table_name='batches' then
   insert into q_tasks(stage,target,item,version)
    select stage,new.code,item,version from q_current where item=new.product and stage in ('IPQC','FQC') and enabled;
 else
   insert into q_tasks(stage,target,item,version)
    select stage,new.lot,item,version from q_current join lots l on l.material=item
    where l.code=new.lot and stage='IQC' and enabled;
 end if;
 return new;
end $$;
create trigger q_batch after insert on batches for each row execute function assign_q_tests();
create trigger q_incoming after insert on incoming_lots for each row execute function assign_q_tests();
create table q_results(
 operation text primary key references events, stage text not null,target text not null, revision int not null,
 readings jsonb not null, defects int not null, passed boolean not null, unique(stage,target,revision),
 foreign key(stage,target) references q_tasks
);
create table q_cases(
 issue text primary key, observation text unique not null references q_results,
 plan text, cause text, prevention text, owner_name text, due date, proposal text references events,
 approval text references events, execution text references events, verification text references events,
 cost numeric(14,2) check(cost>=0), retest text references q_results
);
create table q_samples(
 target text primary key references batches, due date not null, disposal text unique references events
);
create index q_samples_due on q_samples(due) where disposal is null;
create function register_q_samples() returns trigger language plpgsql as $$
begin
 insert into q_samples(target,due)
  select new.code,(new.released at time zone 'Asia/Shanghai')::date+s.retention
  from q_tasks t join q_specs s using(stage,item,version) where t.stage='FQC' and t.target=new.code and s.retention>0;
 return new;
end $$;
create trigger q_release after update of released on batches for each row
 when(old.released is null and new.released is not null) execute function register_q_samples();
create view q_board as
 select t.*,s.samples,s.accept,s.tests,s.retention,o.line,l.zone,l.supplier,b.wo,
 coalesce(i.verdict,b.state) physical,coalesce(l.received,b.qty) quantity
 from q_tasks t join q_specs s using(stage,item,version)
 left join batches b on t.stage<>'IQC' and b.code=t.target left join orders o on b.wo=o.code
 left join lots l on t.stage='IQC' and l.code=t.target left join incoming_lots i on i.lot=l.code;
create trigger protect_q_specs before update or delete on q_specs for each row execute function preserve_audit();
create trigger keep_q_specs before truncate on q_specs for each statement execute function preserve_audit();
create trigger protect_q_results before update or delete on q_results for each row execute function preserve_audit();
create trigger keep_q_results before truncate on q_results for each statement execute function preserve_audit();
