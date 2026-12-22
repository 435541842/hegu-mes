namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

static class FinanceQuery
{
    public static async Task<JsonObject> Read(NpgsqlDataSource source,Staff staff,bool costing,string section,
        string q,int page,string run,CancellationToken ct)
    {
        if(q.Length>100 || run.Length>80 || page is <0 or >1000000)throw new Rule("请检查筛选条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        if(staff.Role=="custom")
        {
            var access=await ScopedAccess.Load(db,staff);
            if(!access.Roles.Any(r=>r.Menus.Contains(costing?"costing":"finance")))throw AccessProfile.Denied();
        }
        else if(staff.Role is not ("admin" or "viewer"))throw AccessProfile.Denied();
        if(costing && run=="")run=await db.Scalar("select code from cost_runs order by created desc,code limit 1");
        var sql=costing?Cost(section):Finance(section);
        var result=await db.Get("select current_date today,coalesce(json_agg(r),'[]') rows from ("+sql+" limit 41 offset @skip) r",
            new {q=q.Trim().ToLowerInvariant(),skip=page*40,run});
        var rows=result["rows"]!.AsArray();
        result["more"]=rows.Count>40;
        if(rows.Count>40)rows.RemoveAt(40);
        if(costing)
        {
            result["run"]=run;
            result["runs"]=(await db.Get("""
                select json_agg(x order by created desc,code) runs from
                (select * from cost_runs order by created desc,code limit 50) x
                """))["runs"]?.DeepClone();
        }
        return result;
    }

    static string Finance(string section)=>section switch
    {
        "payables"=>"""
            select * from ap_balances where strpos(lower(concat_ws(' ',supplier,code,material,name,reference)),@q)>0
            order by updated desc,code
            """,
        "aging"=>"""
            select supplier,count(*) filter(where current_bill) bills,count(*) filter(where not current_bill) pending,
              coalesce(sum(posted) filter(where current_bill),0) posted,
              coalesce(sum(paid) filter(where current_bill),0) paid,
              coalesce(sum(greatest(balance,0)) filter(where current_bill),0) outstanding,
              coalesce(sum(greatest(-balance,0)) filter(where current_bill),0) refund,
              coalesce(sum(balance) filter(where current_bill and balance>0 and overdue<=0),0) upcoming,
              coalesce(sum(balance) filter(where current_bill and balance>0 and overdue between 1 and 30),0) as age30,
              coalesce(sum(balance) filter(where current_bill and balance>0 and overdue between 31 and 60),0) as age60,
              coalesce(sum(balance) filter(where current_bill and balance>0 and overdue between 61 and 90),0) as age90,
              coalesce(sum(balance) filter(where current_bill and balance>0 and overdue>90),0) oldest
            from ap_balances where strpos(lower(supplier),@q)>0 group by supplier order by outstanding desc,supplier
            """,
        "journal"=>"""
            select e.*,p.supplier from ap_entries e join purchase_orders p on p.code=e.po
            where strpos(lower(concat_ws(' ',p.supplier,e.po,e.reference,e.actor,e.kind)),@q)>0 order by seq desc
            """,
        _=>throw new Rule("未知财务页面")
    };

    static string Cost(string section)=>section switch
    {
        "standards"=>"""
            select m.code target,m.name,m.kind,m.unit,c.price,c.revision,c.actor,c.note,c.updated
            from materials m left join current_cost_inputs c on c.target=m.code and c.kind='标准价'
            where strpos(lower(concat_ws(' ',m.code,m.name)),@q)>0 order by m.code
            """,
        "lots"=>"""
            select l.code target,l.material,m.name,m.unit,l.supplier,l.received,p.price purchase,
              c.price,c.revision,c.actor,c.note,c.updated,i.verdict
            from lots l join materials m on m.code=l.material left join incoming_lots i on i.lot=l.code
            left join purchase_orders p on p.code=i.po left join current_cost_inputs c on c.target=l.code and c.kind='批号价'
            where not exists(select 1 from wip_lots w where w.lot=l.code)
            and strpos(lower(concat_ws(' ',l.code,l.material,l.supplier,m.name)),@q)>0
            order by coalesce(p.price,c.price) is null desc,l.received_at desc,l.code
            """,
        "expenses"=>"""
            select b.code target,b.wo,b.product,b.qty,b.closed,c.price,c.revision,c.labor,c.overhead,c.actor,c.note,c.updated
            from batches b left join current_cost_inputs c on c.target=b.code and c.kind='加工费'
            where b.closed is not null and strpos(lower(concat_ws(' ',b.code,b.wo,b.product)),@q)>0
            order by b.closed desc,b.code
            """,
        "stocks"=>"""
            select s.*,m.name,m.unit,round(s.qty*s.price,2) as value from cost_stocks s join materials m on m.code=s.material
            where s.run=@run and strpos(lower(concat_ws(' ',s.material,m.name)),@q)>0 order by s.material
            """,
        "batches"=>"""
            select r.*,round(actual/nullif(qty,0),4) perunit,actual-standard variance from cost_results r
            where run=@run and strpos(lower(concat_ws(' ',batch,wo,product)),@q)>0 order by closed desc,batch
            """,
        "orders"=>"""
            select wo,count(*) batches,sum(qty) qty,string_agg(distinct product,', ') products,
             case when bool_and(actual is not null) then sum(actual) end actual,
             case when bool_and(standard is not null) then sum(standard) end standard,
             case when bool_and(actual is not null and standard is not null) then sum(actual-standard) end variance,
             case when bool_and(actual is not null) then round(sum(actual)/nullif(sum(qty),0),4) end perunit
            from cost_results where run=@run and strpos(lower(wo),@q)>0 group by wo order by max(closed) desc,wo
            """,
        _=>throw new Rule("未知核算页面")
    };
}
