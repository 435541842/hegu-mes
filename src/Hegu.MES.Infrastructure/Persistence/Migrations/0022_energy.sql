-- Configuration, samples and tariffs are append-only. A new point in time starts at version 1.
create table energy_meters(
 meter text not null, revision int not null check(revision>0), kind text not null check(kind in ('电','水','燃气','蒸汽')),
 workshop text not null,line int not null references lines(id),machine text references machines(code),
 starts date not null,ends date check(ends>=starts),billing boolean not null,
 point text not null,digest text,high numeric not null,night numeric not null,gap int not null check(gap between 1 and 48),
 operation text unique not null references events(id) deferrable initially deferred,
 actor text not null,note text not null,created timestamptz not null default clock_timestamp(),
 primary key(meter,revision)
);
create view meter_current as select distinct on(meter) * from energy_meters order by meter,revision desc;
create table energy_rates(
 period date not null,kind text not null check(kind in ('电','水','燃气','蒸汽')),revision int not null check(revision>0),
 normal numeric not null,peak numeric not null,valley numeric not null,hours text not null check(length(hours)=24),
 operation text unique not null references events(id) deferrable initially deferred,
 actor text not null,note text not null,created timestamptz not null default clock_timestamp(),
 primary key(period,kind,revision)
);
create table energy_samples(
 meter text not null,revision int not null,id uuid not null,observed timestamptz not null,
 version int not null default 1,value numeric(21,6),fault text,
 operation text unique references events(id) deferrable initially deferred,
 actor text,note text,created timestamptz not null default clock_timestamp(),
 primary key(meter,observed,version),unique(meter,id),check((value is null)<>(fault is null)),
 foreign key(meter,revision) references energy_meters(meter,revision)
);
create index energy_latest on energy_samples(meter,observed,version desc);
-- Changing this row makes stale repeatable-read cost confirmations fail even for out-of-order inserts.
create table energy_generation(meter text primary key, generation bigint not null);
create trigger protect_energy_meters before update or delete on energy_meters for each row execute function preserve_audit();
create trigger keep_energy_meters before truncate on energy_meters for each statement execute function preserve_audit();
create trigger protect_energy_rates before update or delete on energy_rates for each row execute function preserve_audit();
create trigger keep_energy_rates before truncate on energy_rates for each statement execute function preserve_audit();
create trigger protect_energy_samples before update or delete on energy_samples for each row execute function preserve_audit();
create trigger keep_energy_samples before truncate on energy_samples for each statement execute function preserve_audit();

alter table cost_pools add column gas numeric(18,2) not null default 0 check(gas>=0),
 add column steam numeric(18,2) not null default 0 check(steam>=0), add column energy jsonb;
create or replace view current_pools as select distinct on(period) * from cost_pools order by period,revision desc;
create or replace view cost_shares as
 with weights as (
  select b.code batch,cost_month(b.closed) period,b.closed,b.rules->>'wipMaterial' is not null intermediate,
    coalesce(p.revision,0) revision,p.basis,p.labor,p.depreciation,p.water,p.power,p.gas,p.steam,
    case when p.basis='生产时长' then greatest(0,extract(epoch from b.closed-b.started)) else b.qty end weight
  from batches b left join current_pools p on p.period=cost_month(b.closed) where b.closed is not null
 ), totals as (
  select *,sum(weight) over(partition by period order by closed,batch rows unbounded preceding) cumulative_basis,
   sum(weight) over(partition by period) total from weights
 )
 select batch,period,intermediate,revision,basis,weight,total,
   cost_share(labor,cumulative_basis,weight,total) labor,
   cost_share(depreciation,cumulative_basis,weight,total) depreciation,
   cost_share(water,cumulative_basis,weight,total) water,
   cost_share(power,cumulative_basis,weight,total) power, cost_share(gas,cumulative_basis,weight,total) gas, cost_share(steam,cumulative_basis,weight,total) steam
 from totals;
