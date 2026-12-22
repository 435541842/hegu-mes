namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
sealed class Db(NpgsqlConnection conn, CancellationToken cancellation = default, ILogger? log = null)
{
    NpgsqlCommand Command(string sql, object? p)
    {
        cancellation.ThrowIfCancellationRequested();
        var cmd = new NpgsqlCommand(sql, conn);
        if (p != null) foreach (var prop in p.GetType().GetProperties()) cmd.Parameters.AddWithValue(prop.Name, prop.GetValue(p) ?? DBNull.Value);
        return cmd;
    }
    internal static readonly int SlowMs = TransferStorage.Setting("MES_SLOW_SQL_MS", 200, 20, 30000);

    // The caller is a compile-time method name. Never log SQL text, arguments, or return values.
    void Observe(long started, string caller)
    {
        var ms = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Signals.Query(caller,ms,ms>=SlowMs);
        if (ms >= SlowMs) log?.LogWarning("数据库慢操作 {DbOperation} {DatabaseMs} ms", caller, ms);
    }

    public async Task<int> Exec(string sql, object? p = null, [CallerMemberName] string caller = "", int? timeoutSeconds = null)
    {
        await using var cmd = Command(sql, p);
        if (timeoutSeconds.HasValue) cmd.CommandTimeout = timeoutSeconds.Value;
        using var span = Activity.Current?.Source == MesTracing.Source
            ? MesTracing.Source.StartActivity("db." + caller, ActivityKind.Client) : null;
        span?.SetTag("db.system.name", "postgresql");
        var started = Stopwatch.GetTimestamp();
        try { return await cmd.ExecuteNonQueryAsync(cancellation); }
        catch { span?.SetStatus(ActivityStatusCode.Error); throw; }
        finally { Observe(started, caller); }
    }

    async Task<object?> Value(string sql, object? p, string caller)
    {
        await using var cmd = Command(sql, p);
        using var span = Activity.Current?.Source == MesTracing.Source
            ? MesTracing.Source.StartActivity("db." + caller, ActivityKind.Client) : null;
        span?.SetTag("db.system.name", "postgresql");
        var started = Stopwatch.GetTimestamp();
        try { return await cmd.ExecuteScalarAsync(cancellation); }
        catch { span?.SetStatus(ActivityStatusCode.Error); throw; }
        finally { Observe(started, caller); }
    }

    public async Task<string> Scalar(string sql, object? p = null, [CallerMemberName] string caller = "") =>
        (await Value(sql, p, caller))?.ToString() ?? "";

    public async Task<decimal> Quantity(string sql, object p, [CallerMemberName] string caller = "") =>
        await Value(sql, p, caller) switch
        {
            decimal number => number,
            long count => count,
            int count => count,
            _ => throw new InvalidOperationException("Expected a non-null quantity")
        };

    public async Task<bool> Exists(string sql, object? p = null, [CallerMemberName] string caller = "") =>
        await Scalar(sql, p, caller) != "";

    public async Task<JsonObject?> One(string sql, object? p = null, [CallerMemberName] string caller = "")
    {
        var s = await Scalar("select to_jsonb(r)::text from (" + sql + ") r", p, caller);
        return s == "" ? null : JsonNode.Parse(s)!.AsObject();
    }

    public async Task<JsonObject> Get(string sql, object? p = null, [CallerMemberName] string caller = "") =>
        await One(sql, p, caller) ?? throw new Rule("记录不存在或状态已变化", 409);
}
