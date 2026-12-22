namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

static class SourcingQuery
{
    public static async Task<JsonObject> Read(NpgsqlDataSource source, Staff staff, string section, string q, int page, bool incoming, CancellationToken ct)
    {
        if (q.Length > 100 || page is < 0 or > 1000000) throw new Rule("请检查搜索条件");
        await using var conn = await source.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var db = new Db(conn, ct);
        string[] zones = ["原料库","包材库","冷库"];
        if (staff.Role == "custom")
        {
            var access = await ScopedAccess.Load(db, staff);
            if (!access.Roles.Any(r => r.Menus.Contains(incoming ? "incoming" : "sourcing"))) throw AccessProfile.Denied();
            zones = access.Zones;
        }
        else if (staff.Role is not ("admin" or "leader" or "viewer") && !(incoming && staff.Role is "warehouse" or "qc"))
            throw AccessProfile.Denied();
        if (incoming && section is not ("待检" or "合格" or "不合格" or "全部")) throw new Rule("检验状态错误");
        var query = incoming ? """
            select i.*,l.supplier,l.material,l.zone,l.made,l.expires,l.received,l.received_at,l.qty,l.frozen,m.name,m.unit
            from incoming_lots i join lots l on i.lot=l.code join materials m on l.material=m.code
            where l.zone=any(@zones) and (@section='全部' or i.verdict=@section)
              and strpos(lower(concat_ws(' ',i.lot,i.po,l.supplier,l.material,m.name,i.report)),@q)>0
            order by l.received_at desc,i.lot
            """ : section switch
        {
            "vendors" => """
                select v.*,v.enabled and v.valid>=current_date active from vendors v
                where strpos(lower(concat_ws(' ',supplier,contact,certificate,phone)),@q)>0 order by updated desc,supplier
                """,
            "inquiries" => """
                select r.*,m.name,m.unit,p.code po,p.offer,
                  (select json_agg(x order by not x.active,x.price,x.delivery,x.code) from (
                    select o.*,round(o.price*r.qty,2) total,
                      v.enabled and least(o.valid,v.valid,o.delivery)>=current_date active
                    from offers o join vendors v using(supplier) where o.inquiry=r.code) x) offers
                from inquiries r join materials m on r.material=m.code
                left join purchase_orders p on p.inquiry=r.code and p.status not in ('已驳回','已撤销')
                where strpos(lower(concat_ws(' ',r.code,m.name,r.material,p.code)),@q)>0
                 or exists(select 1 from offers o where o.inquiry=r.code and strpos(lower(o.supplier),@q)>0)
                order by r.created desc,r.code
                """,
            "prices" => """
                select p.code,p.supplier,p.material,p.created,p.price,p.qty,p.status,p.offer,m.name,m.unit,
                  lag(price) over(partition by supplier,material order by p.created,p.code) previous
                from purchase_orders p join materials m on m.code=p.material
                where p.status in ('已批准','部分到货','已收齐','已关闭') and price is not null
                and strpos(lower(concat_ws(' ',p.supplier,p.material,m.name)),@q)>0
                order by p.created desc,p.code
                """,
            "performance" => """
                select supplier,count(*) orders,count(*) filter(where status='已收齐') complete,
                  count(*) filter(where status='已收齐' and lastarrival::date<=due) timely,
                  count(*) filter(where due<current_date and status in ('已批准','部分到货')) overdue,
                  coalesce(sum(passed),0) passed,coalesce(sum(failed),0) failed,
                  count(*) filter(where returned>0) returns
                from purchase_orders p left join (
                  select code,lastarrival,passed,failed,returned from purchase_totals
                ) t using(code)
                where status in ('已批准','部分到货','已收齐','已关闭') and strpos(lower(supplier),@q)>0
                group by supplier order by count(*) desc,supplier
                """,
            "bills" => """
                select p.*,coalesce(c.id,0) previous,c.claimed,c.reference,
                  case when c.snapshot<>p.snapshot then '需重核' when not p.ready then '待处理'
                       when c.id is null then '待对账' when c.claimed=p.payable then '已核对' else '有差异' end result,
                  (select json_agg(x order by id desc) from
                    (select id,reference,checked,claimed,payable,actor,note from purchase_checks where po=p.code order by id desc limit 30) x) history
                from purchase_totals p left join lateral (select * from purchase_checks where po=p.code order by id desc limit 1) c on true
                where strpos(lower(concat_ws(' ',p.code,p.supplier,p.material,p.name,c.reference)),@q)>0
                order by p.updated desc,p.code
                """,
            _ => throw new Rule("未知协同页面")
        };
        var result = await db.Get("select current_date today,coalesce(json_agg(r),'[]') rows from ("+query+" limit 41 offset @offset) r",
            new {q=q.Trim().ToLowerInvariant(),section,zones,offset=page*40});
        var rows = result["rows"]!.AsArray();
        result["more"] = rows.Count > 40;
        if (rows.Count > 40) rows.RemoveAt(40);
        if (!incoming && section == "inquiries")
        {
            var choices = await db.Get("""
                select (select json_agg(m order by code) from (select code,name,unit,kind from materials where kind<>'半成品') m) materials,
                  (select json_agg(supplier order by supplier) from vendors where enabled and valid>=current_date) vendors
                """);
            result["materials"] = choices["materials"]?.DeepClone();
            result["vendors"] = choices["vendors"]?.DeepClone();
        }
        return result;
    }
}
