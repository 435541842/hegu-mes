namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

internal static class MonitorSignals
{
    // Read all live nodes so that a healthy peer cannot clear another node's incident.
    public static async Task Collect(Db db, Dictionary<string,OperationSignal> current)
    {
        var row = await db.Get("""
          with samples as (
            select instance, summary, sampled_at, row_number() over(partition by instance order by sampled_at desc) as n
            from ops_samples where sampled_at between now()-interval '65 seconds' and now()
          ), nodes as (
            select instance, min((summary->'host'->>'hostCpu')::numeric) filter(where n<=3) as cpu,
              count(summary->'host'->>'hostCpu') filter(where n<=3) as measured,
              max((summary->'host'->>'diskFree')::bigint) as disk,
              max((summary->>'headroom')::int) as available,
              min((summary->>'slow')::bigint) as slow,
              min((summary->>'waitMs')::bigint) as waiting
            from samples where n<=3 group by instance having count(*)=3
              and max(sampled_at)>=now()-interval '35 seconds' and max(sampled_at)-min(sampled_at)>=interval '25 seconds'
          )
          select bool_or(cpu>=@cpu and measured=3) cpu,
            bool_or(disk<@bytes) disk, bool_or(available<=@spare) exhausted,
            bool_or(slow>=@threshold) slow, bool_or(waiting>=@wait) blocked
          from nodes
          """,new {
              cpu=TransferStorage.Setting("MES_HOST_CPU_WARN",95,1,100),
              bytes=TransferStorage.Setting("MES_DISK_MIN_MB",1024,1,1048576)*1048576L,
              spare=TransferStorage.Setting("MES_DB_MIN_FREE",2,0,10000),
              threshold=TransferStorage.Setting("MES_SLOW_COUNT_WARN",20,1,1000000),
              wait=TransferStorage.Setting("MES_WAIT_WARN_MS",2000,1,600000)
          });
        foreach (var signal in Evaluate(row)) current.Add(signal.Code,signal);
    }

    internal static IEnumerable<OperationSignal> Evaluate(JsonObject facts)
    {
        if (facts.Flag("cpu")) yield return new("host-cpu","主机 CPU 持续偏高","关注","检查主机负载、并发报表和后台任务",60);
        if (facts.Flag("disk")) yield return new("host-disk","任务目录磁盘空间不足","严重","检查任务文件留存和磁盘空间，保全未交账数据",60);
        if (facts.Flag("exhausted")) yield return new("db-capacity","数据库普通连接余量不足","严重","检查各节点连接池预算与长事务",60);
        if (facts.Flag("slow")) yield return new("db-slow","数据库慢操作密集","关注","查看运行状态的慢操作名和追踪号",60);
        if (facts.Flag("blocked")) yield return new("db-wait","数据库锁等待持续超限","严重","核对持锁事务和热点库存，勿换号重投",60);
    }
}
