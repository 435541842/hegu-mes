namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Data;
using System.Text;
using System.Security.Cryptography;
static class WorkspaceQuery
{
    static string Token(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)).AsSpan(0, 12));

    public static async Task<string> State(NpgsqlDataSource source, bool admin, string terminal, string proof, bool compact, string[] prior, string? login, CancellationToken ct, BatchWindow? window = null, ILogger? log = null)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        // Read the version vector and all requested collections from exactly the same MVCC snapshot.
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var db = new Db(conn, ct, log);
        var row = await db.Get("""
          select epoch,versions,current_date as day,production_date(now()) as production,
          (select count(*) from terminals where expires>now()) as pairing
          from workspace_versions
          """);
        var versions = row["versions"]!.AsObject();
        var identity = Token($"v16|{System.Text.Json.JsonSerializer.Serialize(window)}|{row.Str("epoch")}|{row.Str("day")}|{row.Str("production")}|{login}|{admin}|{terminal}|{proof}|{compact}");
        var partial = prior.Length == Queries.Sections.Length + 1 && prior[0] == identity;
        var vector = new List<string> { identity };
        var sql = new StringBuilder("select json_build_object('today',current_date,'now',now(),'partial',@partial,'cursor',@cursor::text");
        if (!partial) sql.Append(",'productionDay',production_date(now())");
        foreach (var (key, sources, query) in Queries.Sections)
        {
            var bounded = window?.Section(key);
            var dependencies = bounded == null ? sources :
                key == "orderSummary" ? "orders batches" : sources + " " + BatchWindow.Dependencies;
            var tag = Token(key + ":" + string.Join(',', dependencies.Split(' ').Select(s => versions.Str(s))) +
                (key == "terminals" ? row.Str("pairing") : ""));
            vector.Add(tag);
            if (partial && prior[vector.Count - 1] == tag) continue;
            sql.Append($",'{key}',").Append(bounded ?? query);
        }
        sql.Append(")::text");
        if (window != null && (!partial || !prior.SequenceEqual(vector)))
            sql.Insert(0, window.Prefix(false) + BatchWindow.Orders(false) + BatchWindow.Metrics + " ");
        var data = await db.Scalar(sql.ToString(), new { before = window?.Before ?? "", search = window?.Search ?? "", status = window?.Status ?? "", terminal, proof, admin, partial, cursor = string.Join('.', vector), recent = compact ? 25 : 250 });
        await tx.CommitAsync(ct);
        return data;
    }
    public static async Task<object> Events(NpgsqlDataSource source, bool admin, string before, string search, string action, int size, CancellationToken ct, ILogger? log = null)
    {
        // Strictly older than the previous page's final (time, id). Timestamps never round-trip through JS.
        await using var conn = await source.OpenConnectionAsync(ct);
        // Keep the seek and exact action predicates indexable even for prepared plans.
        var seek = before == "" ? "" : "and (at,id)<(select at,id from events where id=@before)";
        var filter = action == "" ? "" : "and action=@action";
        var rows = await new Db(conn, ct, log).Scalar($"""
          select coalesce(json_agg(x order by at desc,id desc),'[]')::text from (
            select id,at,action,actor,case when @admin then full_name else left(full_name,1)||'**' end full_name,device,source_device,wo,batch,lot,qty,case when not @admin and action in ('newUser','editUser','accessChange') then '权限变更' else audit_mask(note) end note
            from events
            where true {seek} {filter}
            and (@search='' or strpos(lower(concat_ws(' ',id,actor,case when @admin then full_name end,wo,batch,lot,device,source_device,case when not @admin and action in ('newUser','editUser','accessChange') then '权限变更' else audit_mask(note) end,action)),lower(@search))>0)
            order by at desc,id desc limit @take
          ) x
          """, new { admin, before, action, search, take = size + 1 });
        var page = System.Text.Json.Nodes.JsonNode.Parse(rows)!.AsArray();
        var more = page.Count > size;
        if (more) page.RemoveAt(size);
        return new { items = page, next = more ? page[size - 1]!["id"]!.ToString() : null };
    }
}
