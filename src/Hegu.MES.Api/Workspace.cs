using Npgsql;
using Microsoft.AspNetCore.SignalR;

static class Workspace
{
    public static async Task<IResult> State(HttpContext c, NpgsqlDataSource source, AccessGate gate)
    {
        var admin = c.User.IsInRole("admin");
        var terminal = gate.OnSite(c) ? TerminalRequest.Browser(c) : "";
        var proof = gate.OnSite(c) ? TerminalRequest.Proof(c) : "";
        var q = c.Request.Query;
        var compact = q["compact"] == "1";
        var window = compact ? new BatchWindow(q["batchBefore"].ToString(), q["batchQ"].ToString().Trim(), q["batchState"].ToString(), q["dashboard"] == "1") : null;
        if (window != null && (window.Before.Length > 200 || window.Search.Length > 100 || window.Status.Length > 30))
            throw new Rule("批次分页或筛选条件超出范围");
        var since = c.Request.Headers["X-Mes-Since"].ToString();
        var staff = Staff.Read(c.User);
        var delta = compact && q["rows"] == "1" ? new WorkspaceDelta(since, new { staff, terminal, proof, window }) : null;
        if (c.User.IsInRole("custom"))
        {
            var state = await ScopedAccess.State(source, staff, terminal, proof, c.RequestAborted, window);
            return delta == null ? Results.Json(state) : new ApiProtocol.Projection(delta.Render(state.ToJsonString(), true));
        }
        var prior = delta?.Prior ?? since.Split('.');
        var data = await WorkspaceQuery.State(source, admin, terminal, proof, compact, prior, c.User.Identity?.Name, c.RequestAborted, window, c.RequestServices.GetRequiredService<ILogger<WorkspaceDelta>>());
        return new ApiProtocol.Projection(delta?.Render(data, false) ?? data);
    }

    public static async Task<IResult> Events(HttpContext c, NpgsqlDataSource source)
    {
        var q = c.Request.Query;
        var before = q["before"].ToString();
        var search = q["q"].ToString().Trim();
        var action = q["action"].ToString();
        var size = int.TryParse(q["size"], out var n) ? n : 50;
        if (search.Length > 100 || action.Length > 40 || before.Length > 200 || size is < 1 or > 250)
            throw new Rule("筛选条件或每页条数超出范围");
        return Results.Json(await WorkspaceQuery.Events(source, c.User.IsInRole("admin"),before, search, action, size, c.RequestAborted, c.RequestServices.GetRequiredService<ILogger<WorkspaceDelta>>()));
    }
}

// A notification is only a hint. Clients also reconcile versions after reconnects and on a timer.
sealed class ChangeListener(NpgsqlDataSource source, IHubContext<Updates> hub, ILogger<ChangeListener> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var conn = await source.OpenConnectionAsync(stop);
                var schema = await ChangeSubscription.Start(conn,stop);
                bool changed = false;
                var notify = new HashSet<string>();
                conn.Notification += (_, msg) =>
                {
                    if (msg.Channel == "hegu_change") changed |= msg.Payload == schema;
                    else if (msg.Channel == "hegu_domain")
                    {
                        try
                        {
                            var envelope = System.Text.Json.JsonSerializer.Deserialize<string[]>(msg.Payload);
                            changed |= envelope?.Length == 3 && envelope[0] == schema;
                        }
                        catch (System.Text.Json.JsonException) { }
                    }
                    else if (msg.Channel == "hegu_transfer")
                    {
                        try
                        {
                            var target = System.Text.Json.JsonSerializer.Deserialize<string[]>(msg.Payload);
                            if (target?.Length == 2 && target[0] == schema) notify.Add(target[1]);
                        }
                        catch (System.Text.Json.JsonException) { }
                    }
                };
                await hub.Clients.All.SendAsync("changed", stop);
                while (!stop.IsCancellationRequested)
                {
                    await conn.WaitAsync(15000, stop);
                    foreach (var user in notify) await hub.Clients.User(user).SendAsync("transfer", stop);
                    notify.Clear();
                    if (!changed) continue;
                    changed = false;
                    await hub.Clients.All.SendAsync("changed", stop);
                }
            }
            catch (Exception e) when (!stop.IsCancellationRequested && e is NpgsqlException or TimeoutException or IOException)
            {
                logger.LogWarning("数据库通知连接不可用，2 秒后重连");
                await Task.Delay(2000, stop);
            }
        }
    }
}
