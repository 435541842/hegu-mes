create table vendors(
 supplier text primary key, contact text not null, phone text not null, certificate text not null,
 valid date not null, enabled boolean not null, revision int not null, editor text not null,
 updated timestamptz not null default now(), note text not null
);
create table inquiries(
 code text primary key, material text not null references materials(code), qty numeric(18,3) not null check(qty>0),
 zone text not null, due date not null, note text not null, actor text not null, created timestamptz not null default now()
);
create table offers(
 code text primary key, inquiry text not null references inquiries(code), supplier text not null references vendors(supplier),
 price numeric(16,4) not null check(price>0), delivery date not null, valid date not null,
 note text not null, actor text not null, created timestamptz not null default now(),
 unique(inquiry,supplier), unique(inquiry,code)
);
alter table purchase_orders add column inquiry text, add column offer text,
 add foreign key(inquiry,offer) references offers(inquiry,code) match full;
create unique index chosen_offer on purchase_orders(inquiry) where status not in ('已驳回','已撤销');
create index supplier_prices on purchase_orders(material,supplier,created desc);
create table incoming_lots(
 lot text primary key references lots(code), po text not null references purchase_orders(code),
 replacement boolean not null, verdict text not null check(verdict in ('历史批次','待检','合格','不合格')),
 inspector text, inspected timestamptz, report text, note text
);
create index incoming_order on incoming_lots(po);
create index incoming_queue on incoming_lots(verdict,lot);
-- Preserve pre-upgrade stock disposition, including chains of exchanges.
with recursive prior(lot,po,replacement) as (
 select lot,po,false from purchase_history where lot is not null
 union all
 select r.lot,p.po,true from prior p join supplier_returns s on s.lot=p.lot join replacements r on r.return_id=s.id
)
insert into incoming_lots(lot,po,replacement,verdict) select lot,po,replacement,'历史批次' from prior;

create table purchase_checks(
 id bigint generated always as identity primary key, po text not null references purchase_orders(code),
 snapshot text not null, payable numeric not null, claimed numeric not null check(claimed>=0),
 reference text not null, actor text not null, note text not null, checked timestamptz not null default now()
);
create index last_check on purchase_checks(po,id desc);
create trigger protect_checks before update or delete on purchase_checks for each row execute function preserve_audit();
create trigger keep_checks before truncate on purchase_checks for each statement execute function preserve_audit();

-- Each accepted lot contributes its own receipt less ALL outbound returns, including exchanges.
-- A replacement only contributes when accepted, even after multiple exchanges.
create view purchase_totals as
with items as (
 select i.*,l.received,l.received_at,l.frozen,
   coalesce(r.sent,0) sent,coalesce(r.outstanding,0) outstanding
 from incoming_lots i join lots l on l.code=i.lot
 left join (select lot,sum(qty) sent,sum(remaining) outstanding from supplier_return_history group by lot) r on r.lot=i.lot
), totals as (
 select po, count(*) batches, count(*) filter(where verdict='合格') passed,
  count(*) filter(where verdict='不合格') failed,
  count(*) filter(where verdict='待检') waiting,
  sum(sent) returned, sum(outstanding) outstanding,
  sum(case when verdict='不合格' then received-sent else 0 end) rejected,
  sum(case when verdict in ('合格','历史批次') then received-sent else 0 end) accepted,
  sum(case when replacement then received else 0 end) replaced,
  max(received_at) filter(where not replacement) lastarrival
 from items group by po
)
select p.*,m.name,m.unit,t.batches,t.passed,t.failed,t.waiting,t.returned,t.outstanding,t.rejected,
 t.accepted,t.replaced,t.lastarrival,round(p.price*t.accepted,2) payable,
 concat_ws('/',p.revision,t.batches,t.passed,t.failed,t.waiting,t.returned,t.outstanding,t.accepted,p.price) snapshot,
 (p.status in ('已收齐','已关闭') and p.price is not null and t.waiting=0 and t.outstanding=0
  and t.rejected=0 and t.accepted between 0 and p.received) ready
from purchase_orders p join totals t on t.po=p.code join materials m on m.code=p.material;
