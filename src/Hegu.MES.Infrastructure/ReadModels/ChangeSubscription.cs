namespace Hegu.MES.Infrastructure;

using Npgsql;
static class ChangeSubscription
{
    public static async Task<string> Start(NpgsqlConnection conn,CancellationToken ct)
    {
        var schema = await new Db(conn, ct).Scalar("select current_schema()");
        await new Db(conn, ct).Exec("listen hegu_domain");
        await new Db(conn, ct).Exec("listen hegu_transfer");
        await new Db(conn, ct).Exec("listen hegu_change");
        return schema;
    }
}
