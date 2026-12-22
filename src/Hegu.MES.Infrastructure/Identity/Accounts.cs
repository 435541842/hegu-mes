namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;
sealed partial class Accounts(NpgsqlDataSource source, bool demo, Microsoft.AspNetCore.DataProtection.IDataProtectionProvider protection)
{
    public async Task<bool> Valid(Staff staff,CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        var db = new Db(conn, ct);
        if (!await staff.Valid(db, demo)) return false;
        await db.Exec("update access_sessions set seen=now() where id=@id and seen<now()-interval '1 minute' and ended is null", new { id = staff.SessionId });
        return true;
    }
    public async Task Manage(Staff staff, JsonObject body)
    {
        await using var conn = await source.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var db = new Db(conn);
        if (!await staff.Valid(db, demo, true)) throw new Rule("请重新登录", 401);
        await Governance.Actor(db,staff);
        await People.Manage(db, staff, body);
        await tx.CommitAsync();

    }
    public async Task<(JsonObject result, string? token)> Device(Staff staff, JsonObject body, string browser)
    {
        await using var conn = await source.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var db = new Db(conn);
        if (!await staff.Valid(db, demo, true)) throw new Rule("请重新登录", 401);
        var (result, token) = await Terminals.Manage(db, staff, body, browser);
        await tx.CommitAsync();
        return (result, token);
    }
    public async Task Logout(Staff staff, bool onsite)
    {
        await using var conn = await source.OpenConnectionAsync();
        await new Db(conn).Exec("insert into access_log(login,onsite,outcome) values(@login,@onsite,'退出'); update access_sessions set ended=now() where id=@id", new { login = staff.Login, onsite, id = staff.SessionId });

    }
}
