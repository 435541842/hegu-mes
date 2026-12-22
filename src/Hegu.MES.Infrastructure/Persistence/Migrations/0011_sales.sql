create table customers(
 name text primary key, contact text not null, phone text not null, address text not null,
 credit numeric(18,2) not null check(credit>=0), days int not null check(days between 0 and 3650),
 enabled boolean not null, revision int not null, editor text not null,note text not null,updated timestamptz not null default now()
);
create table selling_prices(
 customer text references customers(name),product text references products(code),version int not null,
 price numeric(16,4) not null check(price>0),valid date not null,actor text not null,note text not null,
 created timestamptz not null default now(),primary key(customer,product,version)
);
create table sale_terms(
 sale text primary key references sales_orders(code),customer text not null,product text not null,version int not null,
 days int not null,actor text not null,note text not null,created timestamptz not null default now(),
 foreign key(customer,product,version) references selling_prices(customer,product,version)
);
create table sale_dispatch(
 shipment text primary key references shipments(id),sale text not null references sale_terms(sale),exchange text
);
create index sale_delivery on sale_dispatch(sale);
create index exchange_shipments on sale_dispatch(exchange) where exchange is not null;
create table sale_returns(
 code text primary key,shipment text not null references sale_dispatch(shipment),
 kind text not null check(kind in ('退货','换货')),qty int not null check(qty>0),
 reference text not null unique,actor text not null,note text not null,created timestamptz not null default now()
);
create index returned_sales on sale_returns(shipment);
alter table sale_dispatch add foreign key(exchange) references sale_returns(code);
create table collections(
 operation text primary key references events(id) deferrable initially deferred,
 sale text not null references sale_terms(sale),kind text not null check(kind in ('收款','退款')),
 amount numeric(18,2) not null check(amount>0),reference text not null,
 booked date not null,actor text not null,note text not null,created timestamptz not null default now()
);
create unique index collections_ref on collections(kind,lower(reference));
create index collections_sale on collections(sale);
do $$
declare tbl text;
begin
 foreach tbl in array array['selling_prices','sale_terms','sale_dispatch','sale_returns','collections'] loop
  execute format('create trigger protect_sales before update or delete on %I for each row execute function preserve_audit()',tbl);
  execute format('create trigger keep_sales before truncate on %I for each statement execute function preserve_audit()',tbl);
 end loop;
end $$;

create view sales_delivery as
 select d.sale,d.exchange,s.id,s.slip,s.batch,s.customer,s.qty,s.at,
  coalesce(r.credit_qty,0) returned,coalesce(r.replace_qty,0) exchanged,
  s.qty-coalesce(r.credit_qty,0)-coalesce(r.replace_qty,0) eligible
 from sale_dispatch d join shipments s on s.id=d.shipment left join
 (select shipment,sum(qty) filter(where kind='退货') credit_qty,sum(qty) filter(where kind='换货') replace_qty
  from sale_returns group by shipment) r on r.shipment=d.shipment;

create view sale_totals as
with dispatched as (
 select sale,coalesce(sum(qty) filter(where exchange is null),0) sent,
   coalesce(sum(qty) filter(where exchange is not null),0) replaced,
   sum(returned) returned,sum(exchanged) exchanged,min(at)::date first_day,count(*) shipments
 from sales_delivery group by sale
), payments as (
 select sale,sum(case when kind='收款' then amount else -amount end) paid,count(*) vouchers from collections group by sale
), calc as (
 select s.code,s.customer,s.product,s.qty,s.due,s.created,s.cancelled,t.days,t.version,p.price,m.name,
  coalesce(d.sent,0) sent,coalesce(d.returned,0) returned,coalesce(d.exchanged,0)-coalesce(d.replaced,0) exchange_due,
  coalesce(d.replaced,0) replaced,d.first_day+t.days maturity,coalesce(c.paid,0) paid,
  coalesce(d.shipments,0)+coalesce(c.vouchers,0)+coalesce(d.returned+d.exchanged,0) revision
 from sales_orders s join products m on m.code=s.product left join sale_terms t on t.sale=s.code
 left join selling_prices p on (p.customer,p.product,p.version)=(t.customer,t.product,t.version)
 left join dispatched d on d.sale=s.code left join payments c on c.sale=s.code
)
select *,qty-sent remaining,sent-returned-exchange_due delivered,
 round((sent-returned)*price,2) revenue,round((sent-returned)*price,2)-paid balance,current_date-maturity overdue
from calc;

create or replace view sales_progress as
 select s.*,coalesce(a.scheduled,0) as scheduled,
 greatest(0,s.qty-greatest(coalesce(a.scheduled,0),coalesce(d.sent,0))) as remaining,
 coalesce(a.work,'[]'::jsonb) as work
 from sales_orders s left join lateral (
    select sum(p.qty) scheduled,jsonb_agg(jsonb_build_object('wo',p.wo,'qty',p.qty,'line',o.line,
      'day',o.day,'state',o.state,'changed',o.product<>s.product or o.plan<>p.qty) order by o.day,p.wo) work
    from sales_plans p join orders o on o.code=p.wo where p.sale=s.code
 ) a on true left join (
   select l.sale,sum(s.qty) sent from sale_dispatch l join shipments s on s.id=l.shipment
   where l.exchange is null group by l.sale
 ) d on d.sale=s.code;

create view customer_risk as
select c.*,coalesce(t.outstanding,0) outstanding,coalesce(t.late,0) late,coalesce(t.refunds,0) refunds,
 greatest(0,coalesce(t.outstanding,0)-c.credit) excess
from customers c left join (
 select customer,sum(greatest(balance,0)) outstanding,sum(greatest(-balance,0)) refunds,
 sum(balance) filter(where balance>0 and overdue>0) late from sale_totals where not cancelled and price is not null group by customer
) t on t.customer=c.name;
