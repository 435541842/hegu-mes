namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
using Npgsql;

// CommandExecution holds the running batch row until both the adjustment and its signed audit event commit.
static class Corrections
{
    public static async Task<object> Read(string batch, string? search, string kind, string? before, NpgsqlDataSource source)
    {
        if (kind is not ("feed" or "report") || search?.Length > 100 || before?.Length > 200) throw new Rule("筛选条件无效");
        await using var conn = await source.OpenConnectionAsync();
        var rows = await new Db(conn).Scalar("""
          select coalesce(json_agg(x order by at desc,id desc),'[]')::text from (
            select e.id,e.at,e.actor,e.device,e.lot,e.action,e.result->'weighing' weighing,e.qty original_qty,
              coalesce(r.qty,e.qty) qty,r.revision,r.confirmed,r.voided,r.occurred_at,
              exists(select 1 from events u where u.action='undoFeed' and u.original_id=e.id) reversed
            from events e left join reports r on r.id=e.id
            where e.batch=@batch and ((@kind='report' and r.id is not null) or
               (@kind='feed' and e.action in ('feed','sync') and e.qty>0))
            and (@before='' or (e.at,e.id)<(select at,id from events where id=@before and batch=@batch))
            and (@search='' or strpos(lower(concat_ws(' ',e.id,e.lot,e.device,e.actor)),lower(@search))>0)
            order by e.at desc,e.id desc limit 31
          ) x
          """, new { batch, kind, search = search?.Trim() ?? "", before = before ?? "" });
        var items = JsonNode.Parse(rows)!.AsArray();
        var more = items.Count > 30;
        if (more) items.RemoveAt(30);
        return new { items, next = more ? items[29]!["id"]!.ToString() : null };
    }

    public static async Task<(string Device, string Lot, decimal Quantity)> Undo(Db db, JsonObject b, JsonObject p)
    {
        var batch = b.Str("code"); var original = p.Need("original");
        var scan = await db.Get("""
          select device,lot,at,qty from events where id=@original and batch=@batch and action in ('feed','sync') and qty>0
          and not exists(select 1 from events where original_id=@original and action='undoFeed')
          """, new { batch, original });
        var device = scan.Str("device"); var lot = scan.Str("lot");
        var quantity=scan.Num("qty");
        var args = new { batch, lot, device, original, quantity };
        var a = await db.Get("""
          select a.id,l.frozen from allocations a join lots l on l.code=a.lot
          where a.batch=@batch and a.lot=@lot and a.device=@device for update of a,l
          """, args);
        var line = await db.Get("select l.id from lines l join orders o on l.id=o.line where o.code=@wo for share of l", new { wo = b.Str("wo") });
        await Terminals.Available(db, line.Int("id"), device);
        if (a.Flag("frozen")) throw new Rule("该物料已冻结，请先由质检复核");
        if (await db.Exists("select 1 from grants where allocation=@id and active", new { id = a.Str("id") }))
            throw new Rule("请先交账或核账，再撤销投料");
        if (await db.Exists("""
          select 1 from events where batch=@batch and lot=@lot and source_device=@device
          and action='handover' and at>=(select at from events where id=@original)
          """, args)) throw new Rule("原设备已交接该物料，请核对交接记录");
        if (b["config"]?["allocation"]?.ToString() == "指定设备" && await db.Exists("""
          select 1 from allocations where batch=@batch and lot=@lot and device<>@device and qty>0
          """, args)) throw new Rule("物料已指定给其他设备，不能回补到原设备");
        if (await db.Exists("""
          select 1 where (select coalesce(sum(qty),0) from active_inputs
            where batch=@batch and lot=@lot and source_device=@device)-@quantity
            < (select coalesce(sum(qty),0) from events where action='remainder' and batch=@batch and lot=@lot
              and (source_device=@device or source_device is null))
          """, args)) throw new Rule("撤销后实耗不足以覆盖开包退料");
        await db.Exec("update allocations set qty=qty+@quantity where id=@id", new { quantity,id = a.Str("id") });
        return (device, lot,quantity);
    }

}
