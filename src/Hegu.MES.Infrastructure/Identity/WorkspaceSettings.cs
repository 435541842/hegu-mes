namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;

sealed class WorkspaceSettings(NpgsqlDataSource source, bool demo)
{
    public async Task<WorkspacePreferences> Run(Staff staff, WorkspacePreferences? input, CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var db = new Db(conn);
        if (!await staff.Valid(db,demo,input!=null)) throw AccessProfile.Denied();
        var profile = staff.Role=="custom" ? await ScopedAccess.Load(db,staff) : null;
        var now = DateTimeOffset.UtcNow;
        bool Visible(string key) => WorkspaceMenu.Visible(key,staff.Role,profile,now);
        var login = staff.Login;
        var simulated = staff.IsDemo;
        if (input == null)
        {
            var row = await db.One("select revision,pins,density from workspace_preferences where login=@login and simulated=@simulated",new{login,simulated});
            if (row == null) return new(0,[],"standard");
            return new(row.Int("revision"),row["pins"]!.Deserialize<string[]>()!.Where(Visible).ToArray(),row.Str("density"));
        }
        WorkspaceMenu.Check(input.Pins,input.Density,Visible);
        var values = new{login,simulated,input.Pins,input.Density,input.Revision};
        var affected = await db.Exec(input.Revision==0 ? """
            insert into workspace_preferences(login,simulated,pins,density,revision)
            values(@login,@simulated,@pins,@density,1) on conflict do nothing
            """ : """
            update workspace_preferences set pins=@pins,density=@density,revision=revision+1
            where login=@login and simulated=@simulated and revision=@revision
            """,values);
        if (affected!=1) throw new Rule("其他终端已修改常用功能，请重新加载后确认",409);
        await tx.CommitAsync(ct);
        return input with { Revision=input.Revision+1 };
    }
}
