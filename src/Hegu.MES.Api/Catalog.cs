using Npgsql;
using System.Text.Json.Nodes;

// Only server-owned projections and orderings are interpolated. In-use lots stay
// in the terminal cache, while warehouse browsing is independent of this cache.
static class Catalog
{
    public static async Task<IResult> Read(HttpContext c, NpgsqlDataSource source)
    {
        var p = c.Request.Query;
        var kind = p["kind"].ToString();
        string search = p["q"].ToString().Trim(), tab = p["tab"].ToString(), zone = p["zone"].ToString();
        if (search.Length > 200 || !int.TryParse(p["page"], out var page) || page is < 0 or > 1000000) throw new Rule("筛选条件或页码无效");
        return Results.Json(await CatalogQuery.Read(source, kind, search, tab, zone, page, c.RequestAborted));
    }
}
