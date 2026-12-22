using Npgsql;

sealed class ReportScheduler(NpgsqlDataSource pool,bool demo,ILogger<ReportScheduler> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var desk=new DeskService(pool,demo);
        var clean=DateTimeOffset.MinValue;
        while(!stop.IsCancellationRequested)
        {
            try
            {
                if(clean<=DateTimeOffset.UtcNow)
                {
                    await using var conn=await pool.OpenConnectionAsync(stop);
                    await new Db(conn).Exec("delete from report_deliveries where sent<now()-interval '30 days'");
                    clean=DateTimeOffset.UtcNow.AddHours(1);
                }
                if(await desk.Deliver(stop))continue;
            }
            catch(Exception e) when(!stop.IsCancellationRequested)
            {
                log.LogWarning("报表调度失败，稍后重试 {Type} {Code}",e.GetType().Name,(e as PostgresException)?.SqlState);
            }
            await Task.Delay(TimeSpan.FromSeconds(5),stop);
        }
    }
}
