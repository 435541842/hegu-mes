using Npgsql;

sealed class AutomationWorker(NpgsqlDataSource pool,bool demo,ILogger<AutomationWorker> log):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var engine=new AutomationStore(pool,demo);
        while(!stop.IsCancellationRequested)
        {
            try
            {
                if(await engine.Tick(stop))continue;
            }
            catch(Exception e) when(!stop.IsCancellationRequested)
            {
                log.LogWarning("自动化调度暂时不可用 {Type} {Code}",e.GetType().Name,(e as Npgsql.PostgresException)?.SqlState);
            }
            await Task.Delay(TimeSpan.FromSeconds(2),stop);
        }
    }
}

