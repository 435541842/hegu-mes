create table sales_orders(
 code text primary key, customer text not null, product text not null references products(code),
 qty integer not null check(qty>0), due date not null, created timestamptz not null default now(),
 cancelled boolean not null default false
);
create index sales_due on sales_orders(due,code);
create table sales_plans(
 wo text primary key references orders(code), sale text not null references sales_orders(code),
 qty integer not null check(qty>0)
);
create index sales_plan_lookup on sales_plans(sale);
create trigger protect_sales_plan before update or delete on sales_plans for each row execute function preserve_audit();
create trigger keep_sales_plan before truncate on sales_plans for each statement execute function preserve_audit();
create table line_capacity(
 line int not null references lines(id), day date not null, boxes int not null check(boxes>=0), primary key(line,day)
);
create table planning_recipe(
 material text primary key references materials(code), product text not null references products(code)
);
create index orders_mrp on orders(day,line,product) include (code,plan) where state in ('待开工','生产中');
create index if not exists mrp_produced on batches(wo) include (qty);
create view sales_progress as
 select s.*,coalesce(a.scheduled,0) as scheduled,s.qty-coalesce(a.scheduled,0) as remaining,
        coalesce(a.work,'[]'::jsonb) as work
 from sales_orders s left join lateral (
    select sum(p.qty) scheduled,jsonb_agg(jsonb_build_object('wo',p.wo,'qty',p.qty,'line',o.line,
      'day',o.day,'state',o.state,'changed',o.product<>s.product or o.plan<>p.qty) order by o.day,p.wo) work
    from sales_plans p join orders o on o.code=p.wo where p.sale=s.code
 ) a on true;
