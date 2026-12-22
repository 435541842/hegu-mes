namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
using Npgsql;

internal static class PilotInventory
{
    public static async Task<JsonObject> Read(NpgsqlConnectionStringBuilder cfg,string factory,int line)
    {
        cfg.TargetSessionAttributes="read-write";
        cfg.Timeout=5;
        cfg.CommandTimeout=8;
        if(factory!="MAIN")cfg.ConnectionString=await FactoryConnection.Resolve(cfg.ConnectionString,factory);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var conn=new NpgsqlConnection(cfg.ConnectionString);
        await conn.OpenAsync(timeout.Token);
        await using var tx=await conn.BeginTransactionAsync(timeout.Token);
        var db=new Db(conn,timeout.Token);
        await db.Exec("set transaction read only");
        return await db.Get("""
            select (select site=@factory from group_identity) factory,
                (select max(version) from schema_migrations) migration,
                (select count(*)>=2 and count(*) filter(where sync_state in ('sync','quorum'))>=1
                 from pg_stat_replication r where state='streaming' and application_name<>'pg_basebackup'
                 and not exists(select from pg_replication_slots s where s.active_pid=r.pid and slot_type='logical')) replicas,
                (select count(*)>=2 from users where enabled and role_key='admin') admins,
                exists(select from products) and exists(select from materials) catalog,
                exists(select from terminals t where t.line=@line and active and t.proof is not null
                    and t.terminal is not null and not exists(select from device_faults f
                      where f.line=t.line and f.device=t.device and f.closed is null)) terminal,
                not exists(select from grants where active) settled,
                (select coalesce(config->>'printer','包装区 01') from lines where id=@line) primary_printer,
                (select coalesce(config->>'backup','包装区 02') from lines where id=@line) backup_printer
            """,new{factory,line});
    }
}
