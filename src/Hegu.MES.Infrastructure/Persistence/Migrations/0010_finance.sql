-- Append-only AP ledger. Reconfirm after the latest supplier statement changes.
create table ap_entries(
 seq bigint generated always as identity primary key, po text not null references purchase_orders(code),
 operation text unique not null references events(id) deferrable initially deferred,
 check_id bigint not null references purchase_checks(id), kind text not null check(kind in ('确认','付款','退款','发票','红字')),
 amount numeric(20,2) not null check(amount>=0), reference text not null, booked date not null,
 due date, actor text not null, note text not null, created timestamptz not null default now(),
 check((kind='确认')=(due is not null))
);
create unique index ap_reference on ap_entries(kind,lower(reference)) where kind<>'确认';
create unique index ap_statement on ap_entries(check_id) where kind='确认';
create index ap_order on ap_entries(po,seq desc);
create trigger protect_ap before update or delete on ap_entries for each row execute function preserve_audit();
create trigger keep_ap before truncate on ap_entries for each statement execute function preserve_audit();

create view ap_balances as
with ledger as (
 select po,max(seq) revision,max(seq) filter(where kind='确认') posting,
  sum(case kind when '付款' then amount when '退款' then -amount else 0 end) paid,
  sum(case kind when '发票' then amount when '红字' then -amount else 0 end) invoiced
 from ap_entries group by po
), calc as (
 select p.code,p.supplier,p.material,p.name,p.unit,p.accepted,p.price,p.payable,p.updated,p.status,
  c.id statement,c.reference,c.claimed,c.checked,
  coalesce(p.ready and p.snapshot=c.snapshot and p.payable=c.claimed,false) matched,
  coalesce(l.revision,0) revision,coalesce(l.paid,0) paid,coalesce(l.invoiced,0) invoiced,
  a.amount posted,a.booked,a.due,a.check_id
 from purchase_totals p
 left join lateral (select * from purchase_checks where po=p.code order by id desc limit 1) c on true
 left join ledger l on p.code=l.po left join ap_entries a on a.seq=l.posting
)
select *,coalesce(matched and check_id=statement,false) current_bill,
 posted-paid balance,posted-invoiced unbilled,current_date-due overdue
from calc;

-- Keep successive input versions. A calculation stores its own immutable facts.
create table cost_inputs(
 kind text not null check(kind in ('标准价','批号价','加工费')), target text not null,
 revision int not null, price numeric not null check(price>=0), labor numeric not null check(labor>=0),
 overhead numeric not null check(overhead>=0), actor text not null,note text not null,
 updated timestamptz not null default now(), primary key(kind,target,revision)
);
create view current_cost_inputs as
 select distinct on(kind,target) * from cost_inputs order by kind,target,revision desc;
create table cost_runs(
 code text primary key, actor text not null, created timestamptz not null default now(),note text not null
);
create table cost_results(
 run text references cost_runs(code), batch text references batches(code), wo text not null, product text not null,
 qty int not null, closed timestamptz not null, actual numeric, standard numeric, detail jsonb not null,
 primary key(run,batch)
);
create index cost_order on cost_results(run,wo);
create index cost_latest on cost_results(run,closed desc,batch);
create table cost_stocks(
 run text references cost_runs(code), material text references materials(code), qty numeric not null,
 price numeric, primary key(run,material)
);
create trigger keep_cost_inputs before update or delete on cost_inputs for each row execute function preserve_audit();
create trigger keep_cost_runs before update or delete on cost_runs for each row execute function preserve_audit();
create trigger keep_cost_results before update or delete on cost_results for each row execute function preserve_audit();
create trigger keep_cost_stocks before update or delete on cost_stocks for each row execute function preserve_audit();
