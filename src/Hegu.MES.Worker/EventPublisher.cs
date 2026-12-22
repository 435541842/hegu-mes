using Npgsql;

sealed class EventPublisher(NpgsqlDataSource pool, ILogger<EventPublisher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var conn = await pool.OpenConnectionAsync(stop);
                await Outbox.Publish(new Db(conn));
            }
            catch (NpgsqlException e) when (!stop.IsCancellationRequested)
            {
                log.LogWarning("领域通知暂缓，保留待发事件 {Code}", e.SqlState);
                await Task.Delay(3000, stop);
            }
            await Task.Delay(1000, stop);
        }
    }
}
