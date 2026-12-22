-- Accounting periods use Shanghai calendar months, independent of shift boundaries.
create function cost_month(timestamptz) returns date language sql immutable strict as $$
 select date_trunc('month',$1 at time zone 'Asia/Shanghai')::date
$$;
create table cost_fence(singleton boolean primary key check(singleton),generation bigint not null);
create table cost_pools(
 period date not null check(extract(day from period)=1),revision integer not null check(revision>0),
 basis text not null check(basis in ('产量','生产时长')),
 labor numeric(18,2) not null check(labor>=0),depreciation numeric(18,2) not null check(depreciation>=0),
 water numeric(18,2) not null check(water>=0),power numeric(18,2) not null check(power>=0),
 operation text unique not null references events(id) deferrable initially deferred,
 actor text not null,note text not null,created timestamptz not null default clock_timestamp(),primary key(period,revision)
);
create view current_pools as select distinct on(period) * from cost_pools order by period,revision desc;
create table cost_journal(
 seq bigint generated always as identity primary key,
 period date not null check(extract(day from period)=1),revision int not null check(revision>0),
 kind text not null check(kind in ('结转','反结')),voucher text unique not null,
 reversal_of text unique references cost_journal(voucher),
 run text not null references cost_runs(code),operation text unique not null references events(id) deferrable initially deferred,
 amount numeric(24,2) not null check(amount>0),lines jsonb not null check(jsonb_typeof(lines)='array'),
 actor text not null,note text not null,created timestamptz not null default clock_timestamp(),
 check((kind='反结')=(reversal_of is not null)),unique(period,revision)
);
create view cost_periods as select distinct on(period) * from cost_journal order by period,revision desc;
create index cost_period_run on cost_results(run,cost_month(closed),batch);
create trigger protect_pools before update or delete on cost_pools for each row execute function preserve_audit();
create trigger keep_pools before truncate on cost_pools for each statement execute function preserve_audit();
create trigger protect_cost_journal before update or delete on cost_journal for each row execute function preserve_audit();
create trigger keep_cost_journal before truncate on cost_journal for each statement execute function preserve_audit();
create trigger protect_results_truncate before truncate on cost_results for each statement execute function preserve_audit();
create trigger protect_runs_truncate before truncate on cost_runs for each statement execute function preserve_audit();

-- Differences of rounded cumulative amounts preserve each pool to the cent.
create function cost_share(amount numeric, cumulative_basis numeric, weight numeric, total numeric)
returns numeric language sql immutable as $$
 select case when coalesce(amount,0)=0 then 0
   when total>0 then round(amount*cumulative_basis/total,2)-round(amount*(cumulative_basis-weight)/total,2) end
$$;
create view cost_shares as
 with weights as (
  select b.code batch,cost_month(b.closed) period,b.closed,b.rules->>'wipMaterial' is not null intermediate,
    coalesce(p.revision,0) revision,p.basis,p.labor,p.depreciation,p.water,p.power,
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
   cost_share(power,cumulative_basis,weight,total) power
 from totals;
create view locked_costs as
 select r.* from cost_periods p join cost_results r on p.run=r.run and p.period=cost_month(r.closed) where p.kind='结转';

