using Npgsql;
using System.Globalization;

static class Management
{
    static DateOnly Date(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
         && day.Year is >= 2000 and <= 9998 ? day : throw new Rule("请选择有效的起止生产日");

    public static async Task<IResult> Read(HttpContext c, NpgsqlDataSource source)
    {
        if (Staff.Read(c.User).Role is not ("admin" or "leader" or "viewer" or "qc" or "custom")) throw new Rule("当前岗位无管理报表权限", 403);
        var from = Date(c.Request.Query["from"].ToString()); var to = Date(c.Request.Query["to"].ToString());
        if (to < from || to.DayNumber - from.DayNumber >= 93) throw new Rule("起止生产日应为 1 至 93 天");
        return new ApiProtocol.Projection(await ManagementQuery.Read(source, from, to, c.RequestAborted));
    }
}
