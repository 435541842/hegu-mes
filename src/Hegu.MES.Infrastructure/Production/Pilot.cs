namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
using Npgsql;

static class Pilot
{
    public static async Task<string> Policy(Db db, JsonObject p)
    {
        var method = p.Need("method"); var warning = p.Int("warning"); var critical = p.Int("critical");
        if (method is not ("FIFO" or "FEFO") || warning > 365 || critical > warning || p["mandatory"]?.GetValueKind() is not (System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False))
            throw new Rule("请检查发料规则，紧急天数不得大于预警天数，最长 365 天");
        var mandatory = p.Flag("mandatory");
        if (await db.Exec("""
          update stock_policy set method=@method,warning=@warning,critical=@critical,mandatory=@mandatory,revision=revision+1
          where id=1 and revision=@revision
          """, new { method, warning, critical, mandatory, revision = p.Int("revision") }) != 1) throw new Rule("策略已更新，请刷新", 409);
        return $"{method} · 预警 {warning} 天 · 紧急 {critical} 天 · 偏离原因{(mandatory ? "必填" : "选填")}";
    }

    public static async Task<string> Priority(Db db, JsonObject p, string lot)
    {
        var policy = await db.Get("select * from stock_policy where id=1 for share");
        var preferred = await db.Scalar("select first_stock(material,method) from lots cross join stock_policy where code=@lot", new { lot });
        if (preferred == lot) return "";
        var reason = p.Str("overrideReason");
        if (policy.Flag("mandatory") && reason == "" || reason.Length > 200) throw new Rule($"建议先发 {preferred}，请填写偏离原因（最多 200 字）");
        return $" · {policy.Str("method")} 建议 {preferred} · {(reason == "" ? "未填原因" : reason)}";
    }

    public static async Task<string> Read(NpgsqlDataSource source)
    {
        await using var conn = await source.OpenConnectionAsync();
        return await new Db(conn).Scalar("""
          select coalesce(json_agg(t order by severity,owner nulls first,category,code,key),'[]')::text from (
            select i.*,w.owner,w.note,w.updated,coalesce(w.revision,0) revision
            from open_incidents i left join incident_work w on w.incident=i.key
          ) t
          """);
    }

    public static async Task<string> Update(Db db, JsonObject p, string action, string actor, string role)
    {
        var key = p.Str("key");
        if (key.Length is 0 or > 500 || !int.TryParse(p.Str("revision"), out var revision) || revision < 0) throw new Rule("请刷新异常列表");
        var item = await db.Get("select * from open_incidents where key=@key", new { key });
        var category = item.Str("category");
        if (role is not ("admin" or "leader") && !(role == "warehouse" && category is "物料" or "盘点") &&
            !(role == "qc" && category is "质检" or "物料" or "召回") && !(role == "operator" && category is "设备" or "离线" or "打印"))
            throw new Rule("无权处置此类异常", 403);
        var claim = action == "incidentClaim";
        var note = claim ? "认领" : p.Need("note");
        var count = await db.Exec(claim ? """
          insert into incident_work(incident,owner) select @key,@actor where @revision=0
          on conflict(incident) do nothing
          """ : """
          update incident_work set note=@note,updated=now(),revision=revision+1
          where incident=@key and owner=@actor and revision=@revision
          """, new { key, actor, note, revision });
        if (claim && revision > 0 && role is "admin" or "leader")
        {
            note = "接管 · " + p.Need("note");
            count = await db.Exec("""
              update incident_work set owner=@actor,updated=now(),revision=revision+1
              where incident=@key and owner<>@actor and revision=@revision
              """, new { actor, key, revision });
        }
        if (count != 1) throw new Rule("认领人或进度已变，请刷新并核对", 409);
        return $"{item.Str("code")} · {item.Str("title")} · {key} · {note}";
    }
}
