namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;

internal sealed record Observation(DateTimeOffset At, HostReading Host, int HttpP95, int Requests, int Errors,
    long Slow, int Locks, long WaitMs, int Sessions, int Headroom, bool Worker, int Streaming);

internal sealed class OperationsMonitor(NpgsqlDataSource source, RequestWindow requests, ILogger<OperationsMonitor> log) : BackgroundService
{
    readonly Guid instance = Guid.NewGuid();
    readonly HostProbe host = new();
    readonly int days = TransferStorage.Setting("MES_OBSERVE_DAYS",7,1,30);
    long lastSlow, failures;
    DateTimeOffset cleanup;
    volatile Observation? latest;
    public Observation? Latest => latest;
    public long Failures => Interlocked.Read(ref failures);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        do
        {
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                await Sample(deadline.Token);
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                Interlocked.Increment(ref failures);
                log.LogWarning("运行指标采集失败 {Kind}",e.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stop));
    }

    async Task Sample(CancellationToken ct)
    {
        var machine = host.Read();
        var stats = requests.Snapshot().Total;
        var slow = Signals.SlowCount;
        await using var conn = await source.OpenConnectionAsync(ct);
        var db = new Db(conn,ct);
        var health = await db.Get("""
            select (select sum(numbackends) from pg_stat_database) sessions,
              current_setting('max_connections')::int-current_setting('superuser_reserved_connections')::int-
                coalesce(current_setting('reserved_connections',true)::int,0) capacity,
              exists(select 1 from worker_pulse where version=@version and
                seen between clock_timestamp()-interval '60 seconds' and clock_timestamp()) worker,
              (select count(*) from pg_stat_replication r where state='streaming' and application_name<>'pg_basebackup'
                and not exists(select 1 from pg_replication_slots s where s.active_pid=r.pid and s.slot_type='logical')) streaming,
              count(distinct a.pid) locks,
              coalesce((extract(epoch from clock_timestamp()-min(l.waitstart))*1000)::bigint,0) wait
            from pg_stat_activity a join pg_locks l on a.pid=l.pid and not l.granted
            where a.datname=current_database() and a.usename=current_user
            """,new {version=MesRelease.Version});
        var sessions = (int)health.Num("sessions");
        var row = new Observation(DateTimeOffset.UtcNow,machine,stats.P95,stats.Count,stats.Errors,
            slow-lastSlow,(int)health.Num("locks"),Math.Max(0,(long)health.Num("wait")),sessions,
            Math.Max(0,(int)health.Num("capacity")-sessions),health.Flag("worker"),(int)health.Num("streaming"));
        await db.Exec("insert into ops_samples(instance,summary) values(@instance,@summary::jsonb)",
            new {instance,summary=JsonSerializer.Serialize(row,JsonSerializerOptions.Web)});
        latest = row;
        lastSlow = slow;
        if (cleanup <= row.At)
        {
            await db.Exec("""
                delete from ops_samples where ctid in (select ctid from ops_samples
                  where sampled_at < now()-make_interval(days=>@days) order by sampled_at limit 4096)
                """,new {days});
            cleanup = row.At.AddMinutes(30);
        }
    }

    public async Task<JsonObject> Report(CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        var history = await new Db(conn,ct).Scalar("""
            select coalesce(json_agg(t order by t.at),'[]')::text from (
              select date_trunc('minute',sampled_at) as at, max((summary->>'httpP95')::int) as p95,
                max((summary->>'waitMs')::bigint) as wait, max((summary->>'locks')::int) as locks,
                sum((summary->>'slow')::int) as slow, count(distinct instance) as nodes
              from ops_samples where sampled_at between now()-interval '1 hour' and now()
              group by 1) t
            """);
        var result = JsonSerializer.SerializeToNode(new { latest=Latest, failures=Failures, days,
            slowMs=Db.SlowMs, recent=Signals.Recent(), tracing=MesTracing.Enabled },JsonSerializerOptions.Web)!.AsObject();
        result["history"]=JsonNode.Parse(history);
        return result;
    }
}
