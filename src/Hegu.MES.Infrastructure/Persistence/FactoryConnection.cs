namespace Hegu.MES.Infrastructure;

using Npgsql;

// Only process configuration chooses the local MES. No HTTP field can switch its database context.
static class FactoryConnection
{
    internal static async Task<string> Resolve(string original,string code)
    {
        if(!GroupWorkflow.Code(code))throw new InvalidOperationException("工厂编码无效");
        var options=new NpgsqlConnectionStringBuilder(original);
        if(options.Host!.Contains(','))options.TargetSessionAttributes="read-write";
        await using var conn=new NpgsqlConnection(options.ConnectionString);
        await conn.OpenAsync();
        var db=new Db(conn);
        var space=await db.Scalar("""
            select case when site=@code then current_schema()::text
                   when site='MAIN' then (select space from group_nodes where code=@code) end
            from group_identity
            """,new{code});
        if(!System.Text.RegularExpressions.Regex.IsMatch(space,"^plant_[a-f0-9]{32}$") ||
            !await db.Exists($"select 1 from {space}.group_identity where site=@code",new{code}))
            throw new InvalidOperationException("请先在集团管理创建该工厂并检查数据库配置");
        return new NpgsqlConnectionStringBuilder(original){SearchPath=space}.ConnectionString;
    }
    internal static async Task<(string Code,string Name)> Identity(NpgsqlDataSource source,string configured)
    {
        await using var conn=await source.OpenConnectionAsync();
        var row=await new Db(conn).Get("select site,name from group_identity");
        if(row.Str("site")!=(configured==""?"MAIN":configured))throw new InvalidOperationException("工厂入口与数据库不匹配");
        return(row.Str("site"),row.Str("name"));
    }
}
