namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

static class SalesQuery
{
    public static async Task<JsonObject> Read(NpgsqlDataSource source,Staff staff,string menu,string section,string q,int page,CancellationToken ct)
    {
        if(q.Length>100 || page is <0 or >1000000)throw new Rule("请检查筛选条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        if(staff.Role=="custom")
        {
            var access=await ScopedAccess.Load(db,staff);
            if(!access.Roles.Any(r=>r.Menus.Contains(menu)))throw AccessProfile.Denied();
        }
        else if(staff.Role is not ("admin" or "viewer") && !(staff.Role=="leader" && menu is "sales" or "delivery")
            && !(staff.Role=="warehouse" && menu=="delivery"))throw AccessProfile.Denied();
        if(menu=="profit")return await Profit(db,section,q,page);
        var sql=(menu,section) switch
        {
            ("sales","customers")=>"""
              select * from customer_risk where strpos(lower(concat_ws(' ',name,contact,phone)),@q)>0
              order by excess desc,late desc,updated desc,name
              """,
            ("sales","prices")=>"""
              select p.*,m.name,customers.enabled,
                p.version=max(p.version) over(partition by p.customer,p.product) latest
              from selling_prices p join products m on p.product=m.code join customers on p.customer=customers.name
              where strpos(lower(concat_ws(' ',p.customer,p.product,m.name)),@q)>0
              order by created desc,customer,product,version desc
              """,
            ("sales","orders")=>"""
              select s.code,s.customer,s.product,s.name,s.price,s.qty,s.due,s.cancelled,s.sent,s.remaining,s.exchange_due,s.delivered,s.returned,s.revenue,
                c.excess,c.late,s.days,s.version
              from sale_totals s left join customer_risk c on c.name=s.customer
              where strpos(lower(concat_ws(' ',s.code,s.customer,s.product,s.name)),@q)>0 order by s.created desc,s.code
              """,
            ("delivery","orders")=>"""
              select code,customer,product,name,qty,due,sent,remaining,exchange_due,delivered,returned
              from sale_totals where not cancelled and price is not null
               and strpos(lower(concat_ws(' ',code,customer,product,name)),@q)>0
              order by (remaining+exchange_due>0) desc,due,code
              """,
            ("delivery","shipments")=>"""
              select s.id,s.slip,s.customer,s.batch,s.qty,s.at,b.product,d.sale,d.exchange,d.returned,d.exchanged,d.eligible,
                exists(select 1 from recalls where batch=s.batch and status<>'已排除') blocked
              from shipments s join batches b on b.code=s.batch left join sales_delivery d on d.id=s.id
              where strpos(lower(concat_ws(' ',s.slip,s.batch,s.customer,d.sale,d.exchange)),@q)>0
              order by s.at desc,s.id
              """,
            ("delivery","returns")=>"""
              select r.*,s.sale,s.slip,s.customer,s.batch,b.product,
               case when r.kind='换货' then r.qty-coalesce((select sum(qty) from sales_delivery where exchange=r.code),0) else 0 end pending
              from sale_returns r join sales_delivery s on r.shipment=s.id join batches b on b.code=s.batch
              where strpos(lower(concat_ws(' ',r.code,s.sale,s.customer,r.reference,s.slip,s.batch)),@q)>0
              order by r.created desc,r.code
              """,
            ("receivables","balances")=>"""
              select * from sale_totals where not cancelled and sent>0
               and strpos(lower(concat_ws(' ',code,customer,product,name)),@q)>0
              order by (balance>0 and overdue>0) desc,maturity,code
              """,
            ("receivables","credit")=>"""
              select name,credit,outstanding,late,excess,refunds,days from customer_risk
              where strpos(lower(name),@q)>0 order by excess desc,late desc,name
              """,
            ("receivables","history")=>"""
              select c.*,s.customer from collections c join sales_orders s on s.code=c.sale
              where strpos(lower(concat_ws(' ',sale,s.customer,reference,actor)),@q)>0 order by c.created desc,c.operation
              """,
            _=>throw new Rule("未知销售查询")
        };
        var result=await db.Get("select current_date today,coalesce(json_agg(r),'[]') rows from ("+sql+" limit 41 offset @skip) r",
            new {q=q.Trim().ToLowerInvariant(),skip=page*40});
        if(menu=="sales" && section!="customers")
        {
            var options=await db.Get("""
                select (select json_agg(name order by name) from customers where enabled) customers,
                  (select json_agg(x order by code) from (select code,name from products where rules->>'wipMaterial' is null and rules->>'plmStopped' is distinct from 'true') x) products,
                  (select json_agg(y) from (select distinct on(customer,product) customer,product,version,price,valid
                   from selling_prices order by customer,product,version desc) y) prices
                """);
            foreach(var pair in options)result[pair.Key]=pair.Value?.DeepClone();
        }
        return Page(result);
    }

    static JsonObject Page(JsonObject result)
    {
        var rows=result["rows"]!.AsArray();
        result["more"]=rows.Count>40;
        if(rows.Count>40)rows.RemoveAt(40);
        return result;
    }

    static async Task<JsonObject> Profit(Db db,string section,string q,int page)
    {
        var group=section switch
        {
            "orders"=>"code",
            "products"=>"product",
            "customers"=>"customer",
            _=>throw new Rule("未知经营分析")
        };
        // Keys are selected only from the constants above. Missing costs never become zero.
        return Page(await db.Get($"""
            with latest as (select code,created from cost_runs order by created desc,code limit 1),
            costs as (
              select d.sale,case when bool_and(r.actual is not null and r.qty>0)
                then round(sum(r.actual*d.qty/nullif(r.qty,0)),2) end cost
              from sales_delivery d left join cost_results r on r.batch=d.batch and r.run=(select code from latest)
              group by d.sale
            ), selected as materialized (
              select t.code,t.customer,t.product,t.name,t.revenue,t.balance,t.sent,t.returned,t.replaced,c.cost,t.overdue
              from sale_totals t join costs c on c.sale=t.code
              where not t.cancelled and strpos(lower(concat_ws(' ',t.code,t.customer,t.product,t.name)),@q)>0
            ), grouped as (
              select {group} label,string_agg(distinct name,'、' order by name) names,
                case when count(distinct customer)=1 then min(customer) end customer,count(*) orders,
                sum(sent) sent,sum(returned) returned,sum(replaced) replaced,sum(revenue) revenue,
                count(*) filter(where cost is null) missing,
                case when bool_and(cost is not null) then sum(cost) end cost
              from selected group by {group}
            ), slice as (
              select *,revenue-cost profit,round((revenue-cost)*100/nullif(revenue,0),2) margin
              from grouped order by revenue desc,label limit 41 offset @skip
            )
            select (select code from latest) run,
              (select count(*) from shipments s where not exists(select 1 from sale_dispatch d where d.shipment=s.id)) unlinked,
              (select count(*) from sale_totals where price is not null and not cancelled and remaining+exchange_due>0 and due<current_date) lateorders,
              coalesce(sum(revenue),0) revenue,count(*) orders,count(*) filter(where cost is null) missing,
              case when bool_and(cost is not null) then sum(revenue-cost) end profit,
              coalesce(sum(greatest(balance,0)),0) outstanding,
              coalesce(sum(balance) filter(where balance>0 and overdue>0),0) overdue,
              coalesce((select json_agg(x order by revenue desc,label) from slice x),'[]') rows from selected
            """,new {q=q.Trim().ToLowerInvariant(),skip=page*40}));
    }
}
