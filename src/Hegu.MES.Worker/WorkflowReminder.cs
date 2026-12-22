using Npgsql;

sealed class WorkflowReminder(NpgsqlDataSource pool,ILogger<WorkflowReminder> log):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(15));
        do{
            try{
                await Workflow.Remind(pool,stop);
                await LaunchAcceptance.Pulse(pool,stop);
            }
            catch(Exception e) when(!stop.IsCancellationRequested){
                log.LogWarning("审批检查或后台心跳暂未完成 {Kind}",e.GetType().Name);
            }
        }while(await timer.WaitForNextTickAsync(stop));
    }
}

