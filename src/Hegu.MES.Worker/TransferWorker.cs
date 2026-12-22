using System.Text.Json.Nodes;
using Npgsql;
using System.Diagnostics;

sealed class TransferWorker(NpgsqlDataSource transferPool, bool demo, ILogger<TransferWorker> log) : BackgroundService
{
    public static async Task Run(NpgsqlDataSource primary, string cs, bool demo)
    {
        // Bound short background jobs to one shared pool. Long transfers and ERP delivery remain isolated.
        await using var background = TransferStorage.Pool(cs);
        var host = Host.CreateApplicationBuilder();
        StructuredLogging.Configure(host.Logging, "Worker");
        host.Services.AddHostedService<TransferWorker>(sp => new(primary, demo, sp.GetRequiredService<ILogger<TransferWorker>>()));
        host.Services.AddHostedService<EventPublisher>(sp => new(background, sp.GetRequiredService<ILogger<EventPublisher>>()));
        host.Services.AddHostedService<AutomationWorker>(sp=>new(background,demo,sp.GetRequiredService<ILogger<AutomationWorker>>()));
        host.Services.AddHostedService<ReportScheduler>(sp=>new(background,demo,sp.GetRequiredService<ILogger<ReportScheduler>>()));
        host.Services.AddHostedService<WorkflowReminder>(sp=>new(background,sp.GetRequiredService<ILogger<WorkflowReminder>>()));
        host.Services.AddHostedService<ErpSender>(sp=>new(cs,demo,sp.GetRequiredService<ILogger<ErpSender>>()));
        await host.Build().RunAsync();
    }
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(TransferStorage.FilePath("worker"))!);
        if (int.TryParse(Environment.GetEnvironmentVariable("MES_WORKER_PARENT"), out var parent))
        {
            var process = Process.GetProcessById(parent);
            _ = process.WaitForExitAsync(stop).ContinueWith(_ => Environment.Exit(0), stop);
        }
        var read = Environment.GetEnvironmentVariable("MES_READ_DB");
        await using var secondary = string.IsNullOrEmpty(read) ? null : TransferStorage.Pool(read, true);
        await Task.WhenAll(Enumerable.Range(1, TransferStorage.Slots).Select(n => Loop(n, transferPool, secondary, stop)));
    }
    async Task Loop(int slot, NpgsqlDataSource primary, NpgsqlDataSource? secondary, CancellationToken stop)
    {
        var cleanup = DateTime.MinValue;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(700, stop);
                await using var conn = await primary.OpenConnectionAsync(stop);
                var db = new Db(conn,stop);
                long key = long.Parse(await db.Scalar("select hashtextextended(current_schema()||'.mes-worker',@slot)::text", new { slot }));
                if (!await db.Exists("select 1 where pg_try_advisory_lock(@key)", new { key })) continue;
                try
                {
                    if (slot == 1 && cleanup < DateTime.UtcNow)
                    {
                        await Clean(db,stop);
                        cleanup = DateTime.UtcNow.AddMinutes(30);
                    }
                    if (slot == 1)
                    {
                        // After reducing concurrency, an orphan can belong to a retired slot.
                        // Only recover it when its session lock has gone away.
                        await db.Exec("""
                         update transfers set status='排队中',slot=null where slot>@slots and status='处理中'
                          and pg_try_advisory_xact_lock(hashtextextended(current_schema()||'.mes-worker',slot::bigint))
                         """, new { slots = TransferStorage.Slots });
                    }
                    var json = await db.Scalar("""
                    with pick as (select id from transfers where (status='排队中' or (status='处理中' and slot=@slot))
                     and not exists(select 1 from transfer_guard where until_at>now())
                     order by (slot is not null) desc,created,id for update skip locked limit 1)
                    , claimed as (update transfers set slot=@slot,status='处理中',done=0,errors=0,message='',updated=now(),attempt=attempt+1
                    where id=(select id from pick) returning *)
                    select to_jsonb(t)::text from claimed t
                    """, new { slot });
                    if (json == "") continue;
                    var job = JsonNode.Parse(json)!.AsObject();
                    using var trace = MesTracing.Consume(job.Str("traceparent"));
                    var task = new TransferTask(job, conn, primary, secondary, demo, stop);
                    try { await task.Execute(); }
                    catch (Exception e) when (!stop.IsCancellationRequested)
                    {
                        trace?.SetStatus(ActivityStatusCode.Error);
                        log.LogWarning("任务 {Id} 中断 {Type} {Code}", task.Id, e.GetType().Name, (e as PostgresException)?.SqlState);
                        var reason = e switch
                        {
                            Rule r => r.Message,
                            PostgresException p when p.SqlState.StartsWith("23") => "入账冲突，已全部回滚，请重新核对原始记录",
                            IOException => "任务文件读取或写入失败，请检查文件和存储空间",
                            NpgsqlException => "数据库繁忙或连接中断，请重试",
                            _ => "文件格式或数据异常，请核对模板和任务日志"
                        };
                        await task.Fail(reason);
                    }
                }
                finally
                {
                    if (conn.State == System.Data.ConnectionState.Open) await new Db(conn).Exec("select pg_advisory_unlock(@key)", new { key });
                }
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                log.LogWarning("任务调度重连 {Type} {Code}", e.GetType().Name, (e as PostgresException)?.SqlState);
                await Task.Delay(3000, stop);
            }
        }
    }
    static async Task Clean(Db db,CancellationToken stop)
    {
        var identity=await TransferBoundary.Read(db);
        await identity.Bind(TransferStorage.Root!,stop);
        await db.Exec("""
        update transfers set expired=true,status=case when status='待确认' then '已过期' else status end
          where not expired and status not in ('排队中','处理中') and updated<now()-make_interval(days=>@days)
        """, new { days = TransferStorage.Days });
        await db.Exec("delete from domain_outbox where published<now()-interval '7 days'");
        foreach (var file in Directory.EnumerateFiles(TransferStorage.Root!))
        {
            stop.ThrowIfCancellationRequested();
            var key = Path.GetFileName(file);
            if (Path.GetExtension(key) is not (".xlsx" or ".upload" or ".zip" or ".temp") || key.Length < 33 || key[32] != '.' || !Guid.TryParseExact(key[..32], "N", out _) || File.GetLastWriteTimeUtc(file) > DateTime.UtcNow.AddDays(-TransferStorage.Days)) continue;
            if (!await db.Exists("select 1 from transfers where not expired and (source=@key or artifact=@key)", new { key })) File.Delete(file);
        }
    }
}
sealed class TransferTask(JsonObject job, NpgsqlConnection conn, NpgsqlDataSource primary, NpgsqlDataSource? secondary, bool demo, CancellationToken stop)
{
    public readonly Guid Id = Guid.Parse(job.Need("id"));
    public readonly int Attempt = job.Int("attempt");
    public readonly Staff Staff = new(job.Need("actor"), job.Need("role_key"), job.Need("full_name"), job.Need("actor_version"), false);
    public readonly Db Db = new(conn,stop);
    public NpgsqlConnection Connection => conn;
    public CancellationToken Stop => stop;
    public JsonObject Data => job;
    public NpgsqlDataSource? Secondary => secondary;
    public int Total, Errors;
    public string? Artifact;
    public async Task Execute()
    {
        if (!await Staff.ValidAccount(Db, demo)) throw new Rule("账号权限已变更，请重新登录");
        await ScopedAccess.Transfer(Db, Staff, job.Str("kind"));
        if (job.Str("kind") == "业务导入")
        {
            if (Staff.Role is not ("admin" or "custom")) throw new Rule("仅限管理员");
            await BulkImport.Stage(this);
        }
        else await BulkExport.Run(this);
        await Progress(job.Str("stage") == "入账" ? 0 : Total);
        await using var tx = await conn.BeginTransactionAsync(stop);
        if (!await Staff.ValidAccount(Db, demo, true)) throw new Rule("账号权限已变更");
        await ScopedAccess.Transfer(Db, Staff, job.Str("kind"));
        var current = new TransferJob(job.Need("kind"), job.Need("stage"), job.Need("status"), Attempt, Staff.Version);
        var outcome = current.Complete(Errors);
        if (outcome.PostImport) await BulkImport.Apply(this);
        await ScopedAccess.Transfer(Db, Staff, job.Str("kind"));
        if (await Db.Exec("""
          update transfers set status=@state,slot=null,done=@total,total=@total,errors=@errors,artifact=@file,updated=clock_timestamp(),
          message=@message where id=@id and attempt=@attempt and status='处理中'
          """, new { id = Id, attempt = Attempt, state = outcome.Status, total = Total, errors = Errors, file = Artifact, outcome.Message }) != 1) throw new Rule("任务已取消");
        await tx.CommitAsync(stop);
    }
    public async Task Progress(int done, bool pause = true)
    {
        stop.ThrowIfCancellationRequested();
        await using var control = await primary.OpenConnectionAsync(stop);
        var db = new Db(control,stop);
        do
        {
            if (await db.Exec("""
                update transfers set done=@done,total=@total,updated=now(),message=case when exists(select 1 from transfer_guard where until_at>now()) then '扫码繁忙，等待恢复' else '' end
                where id=@id and attempt=@attempt and status='处理中'
                """, new { done, total = Total, id = Id, attempt = Attempt }) != 1) throw new Rule("任务已取消");
            if (!pause || !await db.Exists("select 1 from transfer_guard where until_at>now()")) return;
            await Task.Delay(1500, stop);
        } while (true);
    }
    public async Task Fail(string reason)
    {
        await using var c = await primary.OpenConnectionAsync(stop);
        await new Db(c).Exec("update transfers set status='失败',slot=null,message=@reason,updated=now() where id=@id and status='处理中' and attempt=@attempt", new { reason, id = Id, attempt = Attempt });
    }
}
