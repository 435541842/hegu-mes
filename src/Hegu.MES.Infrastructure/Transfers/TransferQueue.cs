namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
using Npgsql;
using static TransferStorage;

sealed class TransferQueue(NpgsqlDataSource pool,bool demo) : ITransferStore
{
    public async Task Create(Staff staff, Guid id, string kind, string format, string? digest, string? source, string args, CancellationToken ct)
    {
        await using var conn = await pool.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var db = new Db(conn, ct);
        if (!await staff.Valid(db, demo, true)) throw AccessProfile.Denied();
        await ScopedAccess.Transfer(db, staff, kind);
        var actor = staff.Login;
        var data = new { traceparent = MesTracing.CurrentParent, id, actor, role = staff.Role, ver = staff.Version, name = staff.Name, kind, format, digest, source, args, stage = source != null ? "预检" : "导出" };
        var added = await db.Exec("""
        insert into transfers(id,actor,role_key,actor_version,full_name,kind,format,digest,source,params,stage,traceparent)
        values(@id,@actor,@role,@ver,@name,@kind,@format,@digest,@source,@args::jsonb,@stage,@traceparent::text)
        on conflict do nothing
        """, data);
        if (added == 0)
        {
            if (source != null) File.Delete(FilePath(source));
            if (!await db.Exists("select 1 from transfers where id=@id and actor=@actor and role_key=@role and actor_version=@ver and kind=@kind and format=@format and params=@args::jsonb and digest is not distinct from @digest::text", data))
                throw new Rule("该工作簿已提交或任务号重复，请核对任务记录", 409);
        }
        await tx.CommitAsync(ct);
    }
    static long last;
    public static void Slow(NpgsqlDataSource pool)
    {
        long now = Environment.TickCount64;
        var seen = Interlocked.Read(ref last);
        if ((seen != 0 && now - seen < 2500) || Interlocked.CompareExchange(ref last, now, seen) != seen) return;
        _ = Task.Run(async () =>
        {
            try { await using var cmd = pool.CreateCommand("update transfer_guard set until_at=now()+interval '10 seconds'"); await cmd.ExecuteNonQueryAsync(); }
            catch (NpgsqlException) { /* admission control never affects scan receipts */ }
        });
    }

    public async Task<string> List(Staff staff, bool onsite, Guid? before, Guid? focus, CancellationToken ct)
    {
        await using var conn = await pool.OpenConnectionAsync(ct);
        var db = new Db(conn, ct);
        if (!await staff.Valid(db, demo)) throw AccessProfile.Denied();
        bool canExport = true;
        if (staff.Role == "custom")
        {
            var profile = await ScopedAccess.Load(db, staff);
            canExport = profile.Roles.Any(r => r.Actions.Contains("exportTask"));
            onsite = onsite && profile.Roles.Any(r => r.Actions.Contains("importTask"));
        }
        return await db.Scalar("""
              select coalesce(json_agg(t),'[]')::text from (
                select id,kind,format,status,stage,done,total,errors,message,created,updated,attempt,note,
                  actor_version<>@ver as stale,artifact is not null and not expired and actor_version=@ver as downloadable,expired,params
                from transfers where actor=@actor and role_key=@role and ((@onsite and kind='业务导入') or (@canExport and kind<>'业务导入'))
                  and (@focus::uuid is null or id=@focus)
                  and (@before::uuid is null or (created,id)<(select created,id from transfers where id=@before and actor=@actor))
                order by created desc,id desc limit 31
              ) t
              """, new { actor = staff.Login, role = staff.Role, ver=staff.Version, onsite, canExport, before, focus });
    }

    public async Task<JsonObject> Download(Staff staff, Guid id, CancellationToken ct,bool probe=false,bool apply=false)
    {
        await using var conn = await pool.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db = new Db(conn, ct);
        if(!await staff.Valid(db,demo,true))throw AccessProfile.Denied();
        var task = await db.Get("select kind,artifact,actor_version,total,format from transfers where id=@id and actor=@actor and role_key=@role and not expired and artifact is not null for share", new { id, actor = staff.Login, role = staff.Role });
        await ScopedAccess.Transfer(db, staff, task.Str("kind"));
        if(task.Str("actor_version")!=staff.Version)throw AccessProfile.Denied();
        if(task.Str("kind")!="业务导入")
        {
            var label=task.Str("kind")+" · "+task.Str("format")+" · "+task.Int("total")+" 行 · "+id;
            var permit=await ExportGuard.Check(db,staff,label,task.Need("artifact"),apply,probe);
            await tx.CommitAsync(ct);
            if(probe)return permit;
            if(permit.ContainsKey("approval"))throw new Rule("该文件尚未获得导出许可，请从任务中心申请",403);
        }
        return task;
    }

    public async Task Modify(Staff staff, Guid id, Func<TransferJob, TransferChange> decide, CancellationToken ct)
    {
        await using var conn = await pool.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var db = new Db(conn, ct);
        if (!await staff.Valid(db, demo, true)) throw AccessProfile.Denied();
        var row = await db.Get("""
            select kind, stage, status, attempt, actor_version from transfers
            where id=@id and actor=@actor and role_key=@role and not expired
            """, new { id, actor = staff.Login, role = staff.Role });
        var job = new TransferJob(row.Need("kind"), row.Need("stage"), row.Need("status"),
            row["attempt"]!.GetValue<int>(), row.Need("actor_version"));
        await ScopedAccess.Transfer(db, staff, job.Kind);
        var change = decide(job);
        // A worker may claim, finish or cancel this attempt between read and write.
        if (await db.Exec("""
            update transfers set stage=@newStage, status=@newStatus, slot=null, message='', updated=now(),
                note=coalesce(@newNote::text,note), done=case when @reset then 0 else done end
            where id=@id and actor=@actor and role_key=@role and actor_version=@actorVersion
              and status=@status and attempt=@attempt and stage=@stage and not expired
            """, new { id, actor = staff.Login, role = staff.Role, job.ActorVersion, job.Status,
                job.Attempt, job.Stage, newStage = change.Stage, newStatus = change.Status,
                newNote = change.Note, reset = change.ResetProgress }) != 1)
            throw TransferJob.Changed();
        await tx.CommitAsync(ct);
    }
}
