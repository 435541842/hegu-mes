namespace Hegu.MES.Infrastructure;

using Npgsql;
sealed class ReadModels(NpgsqlDataSource source)
{
    public async Task<string> AccessLog(CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        return await new Db(conn, ct).Scalar("select coalesce(json_agg(t order by t.id desc),'[]')::text from (select * from access_log order by id desc limit 100) t");
    }
    public async Task<string> Recalls(CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        return await new Db(conn, ct).Scalar("select coalesce(json_agg(r order by r.updated desc),'[]')::text from recall_summary r");
    }
    public async Task<string> Operations(CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        return await Operations(conn,ct);
    }
    internal static async Task<string> Operations(NpgsqlConnection conn,CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
        select json_build_object('at',now(),'writable',not pg_is_in_recovery() and current_setting('transaction_read_only')='off',
            'connections',(select json_build_object(
                'limit',current_setting('max_connections')::int,
                'reserved',current_setting('superuser_reserved_connections')::int+
                    coalesce(current_setting('reserved_connections',true)::int,0),
                'sessions',(select sum(numbackends) from pg_stat_database),
                'dedicated',current_setting('application_name') ~ '^hegu-api-[a-f0-9]{32}$',
                'connected',count(*),'active',count(*) filter(where state='active'),
                'blocked',count(*) filter(where wait_event_type='Lock'),
                'idleInTransaction',count(*) filter(where state like 'idle in transaction%'))
                from pg_stat_activity where datname=current_database() and usename=current_user
                  and application_name=current_setting('application_name')),
            'migrations',(select json_agg(m order by m.version desc) from schema_migrations m),
            'replicas', (select coalesce(json_agg(json_build_object('name',application_name,'state',state,'sync',sync_state,
              'bytes',pg_wal_lsn_diff(pg_current_wal_lsn(),replay_lsn)) order by pid),'[]'::json)
              from pg_stat_replication r where application_name <> 'pg_basebackup'
                and not exists(select 1 from pg_replication_slots s where s.active_pid=r.pid and s.slot_type='logical')),
            'grants',(select count(*) from grants where active),
            'recoveryHolds', (select coalesce(json_agg(h),'[]') from (
               select a.batch,a.lot,a.device,g.qty,g.expires from grants g
               join allocations a on a.id=g.allocation where g.active and g.blocked
               order by g.expires,g.id limit 20) h),
            'blocked',(select count(*) from grants where active and blocked),
            'expired',(select count(*) from grants where active and not blocked and expires<=now()),
            'issues',(select count(*) from open_issues),
            'worker',exists(select 1 from worker_pulse where version=@version
                 and seen between clock_timestamp()-interval '60 seconds' and clock_timestamp()),
            'pulse',(select seen from worker_pulse),
            'overdue',(select count(*) from wf_cases where status='待审批' and due<=now()),
            'mismatches',(select count(*) from erp_messages where status in ('有差异','待处理')),
            'jobs',(select count(*) from printjobs where state in ('待恢复','待核实')))::text
        """,conn);
        cmd.Parameters.AddWithValue("version", MesRelease.Version);
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }
    public async Task<string> Trace(string code,CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        return await new Db(conn, ct).Scalar(Queries.Trace, new { code });
    }
    public async Task<byte[]?> Photo(string id,CancellationToken ct)
    {
        await using var cmd = source.CreateCommand("select photo from inspections where id=@id");
        cmd.Parameters.AddWithValue("id", id);
        return await cmd.ExecuteScalarAsync(ct) as byte[];
    }
    public async Task<bool> Ready(CancellationToken ct)
    {
        await using var cmd = source.CreateCommand("select not pg_is_in_recovery() and current_setting('transaction_read_only')='off' and exists(select 1 from settings where id=1) and (select count(*)=@latest and max(version)=@latest from schema_migrations)");
        cmd.Parameters.AddWithValue("latest",SchemaMigration.Latest);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }
}
