using Npgsql;

internal static class HealthEndpoints
{
    public static void Map(WebApplication app, NpgsqlDataSource source, ReadModels read)
    {
        app.MapGet("/health/live", () => Results.NoContent()).AllowAnonymous();
        app.MapGet("/health/worker", async (HttpContext c) =>
        {
            c.Response.Headers.CacheControl = "no-store";
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(c.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                if (await LaunchAcceptance.Online(source,timeout.Token)) return Results.NoContent();
            }
            catch (Exception e) when (e is NpgsqlException or OperationCanceledException or TimeoutException) { }
            return Results.StatusCode(503);
        }).AllowAnonymous();
        app.MapGet("/health/ready", async (HttpContext c) =>
        {
            c.Response.Headers.CacheControl = "no-store";
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(c.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                c.Response.Headers["X-Mes-Release"] = MesRelease.Version;
                c.Response.Headers["X-Mes-Pilot-Line"] = PilotRun.Limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (await read.Ready(timeout.Token)) return Results.NoContent();
            }
            catch (Exception e) when (e is NpgsqlException or OperationCanceledException or TimeoutException) { }
            return Results.StatusCode(503);
        }).AllowAnonymous();
    }
}
