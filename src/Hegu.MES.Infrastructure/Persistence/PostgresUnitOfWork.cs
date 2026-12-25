namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
using Npgsql;
using System.Diagnostics;

sealed class PostgresUnitOfWork(NpgsqlDataSource pool, PrintRoutes routes, bool demo,
    ScanAdmission scans, ILogger<PostgresUnitOfWork> log) : IUnitOfWork
{
    readonly int lockMs = TransferStorage.Setting("MES_SCAN_LOCK_MS", 2500, 100, 10000);
    readonly int slowMs = TransferStorage.Setting("MES_SCAN_LIMIT_MS", 500, 100, 10000);

    public async Task<JsonObject> Execute(Staff staff, TerminalIdentity terminal, string action, JsonObject body,
        Func<ICommandSession, Task<JsonObject>> handle)
    {
        if (action != "feed") return await Attempt(staff, terminal, action, body, handle, null);
        var timing = new Timing();
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                try { return await Attempt(staff, terminal, action, body, handle, timing); }
                // A server-confirmed abort is safe to retry once with a fresh transaction.
                // Never retry a connection loss, timeout or ambiguous commit.
                catch (PostgresException e) when (attempt == 0 && e.SqlState is "40P01" or "40001")
                {
                    scans.Metrics.Retried();
                    log.LogWarning("扫码事务已回滚，重新校验并重试一次 {SqlState}", e.SqlState);
                    await Task.Delay(Random.Shared.Next(10, 41));
                }
                catch (PostgresException e) when (e.SqlState == "55P03")
                {
                    scans.Metrics.LockTimeout();
                    log.LogWarning("扫码事务等待数据库锁超时 {LockMs}", lockMs);
                    throw new Rule("扫码等待库存锁超时，请保留原操作号并核对回执", 503);
                }
            }
        }
        finally
        {
            timing.MoveTo(Stage.Done);
            var end = timing.Elapsed;
            scans.Metrics.Record(timing.Open, timing.Work, timing.Commit, end);
            if (end >= slowMs)
                log.LogWarning("扫码慢事务 TotalMs={TotalMs} OpenMs={OpenMs} WorkMs={WorkMs} CommitMs={CommitMs}",
                    end, timing.Open, timing.Work, timing.Commit);
        }
    }

    enum Stage { Open, Work, Commit, Done }

    sealed class Timing
    {
        readonly long start = Stopwatch.GetTimestamp();
        long last;
        Stage stage;
        public long Elapsed => (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        public long Open, Work, Commit;

        // Charge failure and rollback time to the stage that was actually running.
        public void MoveTo(Stage next)
        {
            long now = Elapsed, delta = now - last;
            switch (stage)
            {
                case Stage.Open: Open += delta; break;
                case Stage.Work: Work += delta; break;
                case Stage.Commit: Commit += delta; break;
            }
            last = now;
            stage = next;
        }
    }

    async Task<JsonObject> Attempt(Staff staff, TerminalIdentity terminal, string action, JsonObject body,
        Func<ICommandSession, Task<JsonObject>> handle, Timing? timing)
    {
        timing?.MoveTo(Stage.Open);
        await using var conn = await pool.OpenConnectionAsync();
        timing?.MoveTo(Stage.Work);
        await using var tx = await conn.BeginTransactionAsync(action is "energyPost" or "costRun" or "costClose" ? System.Data.IsolationLevel.RepeatableRead : System.Data.IsolationLevel.ReadCommitted);
        var db = new Db(conn, log: log);
        if (timing != null)
            await db.Exec("select set_config('lock_timeout',@duration,true),set_config('mes.audit_actor',@login,true)",
                new { duration = lockMs + "ms", staff.Login });
        if (!await staff.Valid(db, demo, true)) throw new Rule("账号状态已变更，请重新登录", 401);
        if (timing == null) await Governance.Actor(db,staff);
        var right = staff.Role == "custom" ? await ScopedAccess.Check(db, staff, action, body) : null;
        await Terminals.Check(db, staff, terminal, action, body);
        var result = await handle(new CommandSession(db, routes, conn) { AuthorizedRole = right?.Template });
        if (right?.Until <= DateTimeOffset.UtcNow) throw AccessProfile.Denied();
        timing?.MoveTo(Stage.Commit);
        await tx.CommitAsync();
        return result;
    }
}
sealed class CommandSession(Db db, PrintRoutes routes, NpgsqlConnection connection) : ICommandSession, IIdentity, IOperations
{
    public string? AuthorizedRole { get; init; }
    public IAuditRepository Audit { get; } = new AuditRepository(db);
    public IProductionRepository Production { get; } = new ProductionRepository(db);
    public ICatalogRepository Catalog { get; } = new CatalogRepository(db);
    public IStockRepository Stock { get; } = new StockRepository(db);
    public IDispatchRepository Dispatch { get; } = new DispatchRepository(db);
    public IIdentity Identity => this;
    public IOperations Support => this;
    public IOverview Overview { get; } = new Overview(db);
    public IWorkforce Workforce { get; } = new Workforce(db);
    public IScheduling Scheduling { get; } = new Scheduling(db);
    public IDevelopment Development { get; } = new Development(db);
    public IQualityManagement Qms { get; } = new QualityManagement(db);
    public IEquipment Equipment { get; } = new Equipment(db);
    public IStorage Storage { get; } = new Storage(db);
    public ISales Sales { get; } = new Sales(db);
    public IGroup Group { get; } = new GroupStore(db);
    public IEnergy Energy { get; } = new Energy(db);
    public IFinance Finance { get; } = new Finance(db,connection);
    public IPurchasing Purchasing { get; } = new Purchasing(db);
    public IPlanning Planning { get; } = new PlanningRepository(db);
    public IIntermediateStock Intermediate { get; } = new IntermediateStock(db);
    public IInventory Inventory { get; } = new Inventory(db);
    public IPrinting Printing { get; } = new Printing(db, routes);
    public IQuality Quality(string batch) => new Quality(db, batch);
    public Task<bool> SupervisorEnabled() => db.Exists("select 1 from settings where id=1 and supervisor_enabled for share");
    public Task Available(int line, string device) => Terminals.Available(db, line, device);
    public Task Fault(Staff staff, JsonObject p, bool restore) => Terminals.Fault(db, staff, p, restore);
    public Task<string> ScanTrial(Staff staff, JsonObject p, JsonObject response, bool finish) => Terminals.ScanTrial(db, staff, p, response, finish);
    public Task<string> Policy(JsonObject p) => Pilot.Policy(db, p);
    public Task<string> Priority(JsonObject p, string lot) => Pilot.Priority(db, p, lot);
    public Task<string> Update(JsonObject p, string action, string actor, string role) => Pilot.Update(db, p, action, actor, role);
    public Task<(string, int)> Recall(JsonObject p, string action, JsonObject batch, string actor, string id, Func<string, int, Task> record) => Recalls.Apply(db, p, action, batch, actor, id, record);
    public Task<(string Device, string Lot, decimal Quantity)> Undo(JsonObject b, JsonObject p) => Corrections.Undo(db, b, p);
    public Task<string> Configure(Staff staff, JsonObject p) => ProductionDay.Configure(db, staff, p);
    public Task<string> Record(Staff staff, JsonObject p, bool accept) => ProductionDay.Record(db, staff, p, accept);
    public Task<JsonObject> Import(Staff staff, JsonObject p) => BusinessImport.Process(db, staff, p, false);
}
