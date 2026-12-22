namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;
static class CatalogQuery
{
    public static async Task<object> Read(NpgsqlDataSource source, string kind, string search, string tab, string zone, int page, CancellationToken ct)
    {
        const int size = 100;
        var query = kind switch
        {
            "lots" => """
                with page as materialized (
                 select l.*,w.batch wip_batch,upstream_frozen(l.code) upstream,
                   coalesce((select state<>'已放行' from batches where code=w.batch),false) wip_pending,
                   m.name,m.unit,policy.warning as warn,policy.critical as urgent,policy.method
                 from lots l join materials m on m.code=l.material left join wip_lots w on w.lot=l.code cross join stock_policy policy
                 where (@q='' or strpos(lower(concat_ws(' ',l.code,l.material,l.supplier,l.zone,m.name)),lower(@q))>0)
                   and (@zone in ('','全部仓区') or l.zone=@zone)
                   and case @tab when '自制半成品' then w.lot is not null
                     when '临期预警' then not l.frozen and not upstream_frozen(l.code) and l.expires between current_date and current_date+policy.warning
                     and (l.qty>0 or exists(select 1 from allocations x where x.lot=l.code and x.qty>0))
                     when '冻结或过期' then l.frozen or upstream_frozen(l.code) or l.expires<current_date else true end
                  order by expires,code offset @skip limit 101
                ), pref as materialized (select material,first_stock(material,method) preferred_code from (select distinct material,method from page) d)
                select x.*,p.preferred_code,s.expires preferred_expires,coalesce(a.on_line,0) on_line,coalesce(a.reserved,0) reserved,
                  x.expires-current_date as diff,x.frozen or x.upstream or x.expires<current_date as danger,x.expires<=current_date+x.warn as warning,
                  x.expires<=current_date+x.urgent as critical,p.preferred_code=x.code as preferred,
                  case when x.wip_pending then '冻结待检' when x.upstream then '上游冻结' when x.frozen then '已冻结' when x.expires<current_date then '已过期'
                  when x.expires<=current_date+x.warn then (x.expires-current_date)||' 天到期' else '正常' end status
                from page x join pref p using(material) left join lots s on s.code=p.preferred_code
                left join lateral(select sum(qty) on_line,sum(reserved) reserved from allocations where lot=x.code) a on true
                order by x.expires,x.code
                """,
            "orders" => """
                select o.*,p.name,coalesce(b.done,0) done,b.batch from orders o join products p on p.code=o.product
                left join lateral(select sum(qty) done,(array_agg(code order by started desc))[1] batch from batches where wo=o.code) b on true
                where @q='' or strpos(lower(concat_ws(' ',o.code,p.name,o.product,o.state,o.day,o.line)),lower(@q))>0
                order by o.day desc,o.code desc offset @skip limit 101
                """,
            "supplierReturns" => """
                select h.* from supplier_return_history h
                where (@tab<>'待到货' or h.remaining>0)
                and (@q='' or strpos(lower(concat_ws(' ',h.lot,h.slip,h.material,h.name,h.supplier)),lower(@q))>0
                    or exists(select 1 from replacements p where p.return_id=h.id
                       and strpos(lower(concat_ws(' ',p.lot,p.slip)),lower(@q))>0))
                order by h.at desc,h.id desc offset @skip limit 101
                """,
            "replacements" => """
                select p.*,e.at,e.qty,e.actor,l.made,l.expires,l.frozen from replacements p
                join events e on e.id=p.id join lots l on l.code=p.lot
                where p.return_id=@q order by e.at desc,e.id desc offset @skip limit 101
                """,
            "partners" => "select * from partners where @q='' or strpos(lower(kind||' '||name),lower(@q))>0 order by name,kind offset @skip limit 101",
            "shipments" => "select * from dispatch_notes d where @q='' or strpos(lower(d::text),lower(@q))>0 order by at desc,id desc offset @skip limit 101",
            "jobs" => "select * from printjobs d where @q='' or strpos(lower(d::text),lower(@q))>0 order by at desc,id desc offset @skip limit 101",
            "counts" => "select * from count_history d where (@q='' or strpos(lower(d::text),lower(@q))>0) and (@zone in ('','全部仓区') or zone=@zone) and (@tab<>'盘点待确认' or status='待确认') order by at desc,id desc offset @skip limit 101",
            _ => throw new Rule("列表不存在")
        };
        await using var conn = await source.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("select coalesce(json_agg(t),'[]')::text from (" + query + ") t", conn);
        cmd.Parameters.AddWithValue("q", search); cmd.Parameters.AddWithValue("tab", tab); cmd.Parameters.AddWithValue("zone", zone);
        cmd.Parameters.AddWithValue("skip", page * size);
        var data = JsonNode.Parse((string)(await cmd.ExecuteScalarAsync(ct))!)!.AsArray();
        var more = data.Count > size;
        if (more) data.RemoveAt(size);
        return new { items = data, more, page };
    }
}
