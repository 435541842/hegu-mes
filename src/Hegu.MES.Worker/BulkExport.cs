using static Hegu.MES.Application.ExportPolicy;
using Npgsql;
using System.Text.Json.Nodes;
using System.Data;
using System.Globalization;

static class BulkExport
{
    static readonly Dictionary<string, (string headers, string sql)> Queries = new()
    {
        ["操作流水"] = ("操作号,时间,操作,账号,姓名,设备,工单,批次,批号,数量,说明", "select id,to_char(at,'YYYY-MM-DD HH24:MI:SS'),action,actor,left(full_name,1)||'**',device,wo,batch,lot,qty,case when action in ('newUser','editUser','accessChange') then '权限变更' else audit_mask(note) end from events where at>=@start and at<@endDay order by at desc,id desc"),
        ["生产工单"] = ("工单号,计划日,产线,产品,计划箱数,已报箱数,状态", "select o.code,o.day::text,o.line,o.product,o.plan,coalesce(b.done,0),o.state from orders o left join (select wo,sum(qty) done from batches group by wo) b on b.wo=o.code where o.day>=@start and o.day<@endDay and (@line=0 or o.line=@line) order by o.day desc,o.code desc"),
        ["库存明细"] = ("批号,物料,名称,单位,供应商,仓区,生产日,到期日,在库,线边,预留,冻结", "select l.code,material,m.name,m.unit,supplier,zone,made::text,expires::text,l.qty,coalesce(a.qty,0),coalesce(a.reserved,0),case when frozen or upstream_frozen(l.code) then '是' else '否' end from lots l join materials m on m.code=l.material left join (select lot,sum(qty) qty,sum(reserved) reserved from allocations group by lot) a on a.lot=l.code order by l.expires,l.code"),
        ["客商档案"] = ("类别,客商", "select kind,name from partners order by kind,name"),
        ["质检记录"] = ("记录号,时间,批次,检查,结果,说明", "select id,to_char(at,'YYYY-MM-DD HH24:MI:SS'),batch,kind,case when passed then '合格' else '不合格' end,note from inspections where at>=@start and at<@endDay order by at desc,id desc"),
        ["报工记录"] = ("记录号,报工时间,生产日,班次,产线,工单,批号,箱数,报废kg,散料kg,状态", "select r.id,to_char(occurred_at,'YYYY-MM-DD HH24:MI:SS'),d::text,case when occurred_at<shift_at(d,true) then '白班' else '夜班' end,o.line,b.wo,b.code,r.qty,scrap_kg,loose_kg,case when voided then '作废' when confirmed then '确认' else '待确认' end from reports r join batches b on b.code=r.batch join orders o on o.code=b.wo cross join lateral(select production_date(occurred_at) d) z where occurred_at>=shift_at(@start,false) and occurred_at<shift_at(@endDay,false) and (@line=0 or o.line=@line) order by occurred_at desc,r.id desc"),
        ["出货记录"] = ("出货单,时间,成品批号,客户,箱数", "select slip,to_char(at,'YYYY-MM-DD HH24:MI:SS'),batch,customer,qty from shipments where at>=@start and at<@endDay order by at desc,id desc")
    };
    public static async Task Run(TransferTask task)
    {
        for (int i = 0; ; i++)
        {
            try { await Export(task); return; }
            catch (PostgresException e) when (e.SqlState == "40001" && i < 2)
            {
                await Task.Delay(2000 * (i + 1), task.Stop);
                task.Total = 0;
                await task.Progress(0);
            }
        }
    }
    static async Task Export(TransferTask task)
    {
        var kind = task.Data.Need("kind"); var format = task.Data.Need("format");
        var p = task.Data["params"]!.AsObject();
        Check(kind, format, p, task.Staff);
        var (headers, sql) = Queries[kind];
        headers+=",内部资料 · "+task.Staff.Login+" · "+task.Id.ToString("N")[..10];
        var from=sql.IndexOf(" from ",StringComparison.Ordinal);
        sql=sql.Insert(from,",@watermark");
        bool historical = kind is not ("库存明细" or "客商档案");
        await using var replica = task.Secondary != null && historical ? await task.Secondary.OpenConnectionAsync(task.Stop) : null;
        if (replica != null)
        {
            // Reject lagging readers. Do not shift expensive work to the writable node on failure.
            var fence = await task.Db.Scalar("select pg_current_wal_insert_lsn()::text");
            for (int i = 0; !await new Db(replica,task.Stop).Exists("select 1 where pg_is_in_recovery() and pg_last_wal_replay_lsn()>=@fence::pg_lsn", new { fence }); i++)
            {
                if (i >= 10) throw new Rule("只读备库延迟过高，请稍后重试");
                await Task.Delay(300, task.Stop);
            }
        }
        var conn = replica ?? task.Connection;
        await task.Progress(0);
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead, task.Stop);
        var readerDb=new Db(conn,task.Stop);
        await readerDb.Exec("set transaction read only;set local timezone='Asia/Shanghai';set local max_parallel_workers_per_gather=0;set local work_mem='16MB'");
        if(replica!=null)
        {
            if(!await readerDb.Exists("select 1 where pg_is_in_recovery()"))
                throw new Rule("备库角色已变化，请重新核对任务",409);
            var identity=await TransferBoundary.Read(task.Db);
            await identity.VerifySnapshot(readerDb,task.Id,task.Attempt);
        }
        void Params(NpgsqlCommand cmd)
        {
            cmd.Parameters.AddWithValue("watermark",task.Staff.Login+" / "+task.Id.ToString("N")[..10]);
            if (!historical) return;
            cmd.Parameters.AddWithValue("start", Day(p, "from"));
            cmd.Parameters.AddWithValue("endDay", Day(p, "to").AddDays(1));
            cmd.Parameters.AddWithValue("line", (int)p.Num("line"));
        }
        await using var count = new NpgsqlCommand("select count(*) from (" + sql[..sql.LastIndexOf(" order by ", StringComparison.Ordinal)] + ") x", conn);
        Params(count);
        task.Total = checked((int)(long)(await count.ExecuteScalarAsync(task.Stop))!);
        if (task.Total < 50000)
        {
            await Stream(task, conn, sql, headers.Split(','), format == "csv", Params);
            await tx.CommitAsync(task.Stop);
            return;
        }
        // Close the snapshot before CPU-heavy compression, throttling or client downloads.
        using var spool = new FileStream(TransferStorage.FilePath(Guid.NewGuid().ToString("N") + ".temp"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 262144, FileOptions.DeleteOnClose);
        var columns = headers.Split(',');
        int n = 0;
        using (var binary = new BinaryWriter(spool, System.Text.Encoding.UTF8, true))
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            Params(cmd);
            await using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, task.Stop);
            while (await reader.ReadAsync(task.Stop))
            {
                for (int i = 0; i < columns.Length; i++)
                {
                    switch (reader.GetValue(i))
                    {
                        case DBNull: binary.Write((byte)0); break;
                        case int num: binary.Write((byte)1); binary.Write(num); break;
                        case long value: binary.Write((byte)2); binary.Write(value); break;
                        case decimal qty: binary.Write((byte)3); binary.Write(qty); break;
                        case string s: binary.Write((byte)4); binary.Write(s); break;
                        default: throw new Rule("导出字段类型异常");
                    }
                }
                if (++n % 100000 == 0) await task.Progress(0, false);
            }
        }
        if (n != task.Total) throw new Rule("导出行数校验失败");
        await tx.CommitAsync(task.Stop);
        spool.Position = 0;
        using var input = new BinaryReader(spool);
        bool csv = format == "csv";
        var file = Guid.NewGuid().ToString("N") + (csv ? ".zip" : ".xlsx");
        var path = TransferStorage.FilePath(file);
        try
        {
            using var output = new WorkbookOutput(path, columns, csv);
            var values = new object?[columns.Length];
            for (int j = 0; j < n; j++)
            {
                if (j % 10000 == 0) await task.Progress(j);
                for (int i = 0; i < values.Length; i++)
                    values[i] = input.ReadByte() switch { 0 => null, 1 => input.ReadInt32(), 2 => input.ReadInt64(), 3 => input.ReadDecimal(), 4 => input.ReadString(), _ => throw new InvalidDataException() };
                output.Add(values);
            }
            task.Artifact = file;
        }
        catch { File.Delete(path); throw; }
    }
    public static async Task Stream(TransferTask task, NpgsqlConnection conn, string sql, string[] header, bool csv, Action<NpgsqlCommand>? parameters, bool error = false)
    {
        var file = Guid.NewGuid().ToString("N") + (csv ? ".zip" : ".xlsx");
        var path = TransferStorage.FilePath(file);
        try
        {
            int n = 0;
            await using var cmd = new NpgsqlCommand(sql, conn);
            parameters?.Invoke(cmd);
            await using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, task.Stop);
            using var writer = new WorkbookOutput(path, header, csv);
            var cells = new object[header.Length];
            while (await reader.ReadAsync(task.Stop))
            {
                for (int i = 0; i < cells.Length; i++) cells[i] = reader.GetValue(i);
                writer.Add(cells);
                if (++n % 5000 == 0) await task.Progress(error ? task.Total : n);
            }
            if (n != (error ? task.Errors : task.Total)) throw new Rule("导出行数校验失败");
            task.Artifact = file;
        }
        catch { File.Delete(path); throw; }
    }
}
