namespace Hegu.MES.Infrastructure;

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Npgsql;

sealed class PrintRoutes
{
    readonly Dictionary<string, string> queues;
    public bool Lab { get; }
    public PrintRoutes(bool demo, bool test, string config)
    {
        Lab = demo && test;
        queues = Lab ? new() { ["试验主机"] = "lab", ["试验备机"] = "lab-backup", ["试验断连"] = "lab-timeout" }
            : demo || config == "" ? new() : JsonSerializer.Deserialize<Dictionary<string, string>>(config) ?? throw new InvalidOperationException("打印配置为空");
        if (queues.Any(x => string.IsNullOrWhiteSpace(x.Key) || !Regex.IsMatch(x.Value, @"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,126}\z")))
            throw new InvalidOperationException("打印队列名称无效");
    }
    public string? Queue(string? printer) => printer == null ? null : queues.GetValueOrDefault(printer);
}

// Commit ownership before any external I/O. An ambiguous outcome must never re-enter the queue.
sealed class PrintDispatcher(NpgsqlDataSource source, PrintRoutes routes, ILogger<PrintDispatcher> log) : BackgroundService
{
    static string Label(JsonObject job)
    {
        var batch = job.Str("batch"); var product = job.Str("product");
        if (job.Int("qty") > 9999) throw new Rule("超过试点模板单次 9999 张上限，未发送");
        if (!Regex.IsMatch(batch, @"\A[A-Za-z0-9_-]{1,24}\z") || !Regex.IsMatch(product, @"\A[A-Za-z0-9_.-]{1,24}\z"))
            throw new Rule("批号或产品编码不适用当前标签模板");
        return $"^XA^PW800^LL400^FO40,40^BQN,2,7^FDLA,{batch}^FS^FO310,80^A0N,32,19^FD{product}^FS^FO310,155^A0N,30,19^FD{batch}^FS^PQ{job.Int("qty")}^XZ";
    }

    async Task<string> Send(string spool, string label, CancellationToken stop)
    {
        if (routes.Lab)
        {
            if (spool == "lab-timeout") throw new TimeoutException();
            return "测试队列 " + label;
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var process = new Process
        {
            StartInfo = new("/usr/bin/lp")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                ArgumentList = { "-d", spool, "-o", "raw" }
            }
        };
        if (!process.Start()) throw new IOException();
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            await process.StandardInput.WriteAsync(label.AsMemory(), timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode != 0) throw new IOException();
            var receipt = (await output).Trim();
            return "队列已接收 · " + receipt[..Math.Min(receipt.Length, 150)];
        }
        finally
        {
            if (!process.HasExited) process.Kill();
        }
    }

    async Task<bool> Dispatch(CancellationToken stop)
    {
        JsonObject? job;
        string label;
        await using (var conn = await source.OpenConnectionAsync(stop))
        {
            var db = new Db(conn);
            await db.Exec("""
              update printjobs set state='待核实',dispatch_note='发送中断，请核实实物',revision=revision+1
              where state='发送中' and opened_at<now()-interval '2 minutes'
              """);
            await using var tx = await conn.BeginTransactionAsync(stop);
            job = await db.One("""
              select j.*,b.product from printjobs j join batches b on b.code=j.batch
              where j.state='待发送' and not exists(select 1 from recalls r where r.batch=b.code and r.status<>'已排除')
              order by j.at,j.id limit 1 for update of j,b skip locked
              """);
            if (job == null) return false;
            if (await db.Exists("select 1 from recalls where batch=@batch and status<>'已排除'", new { batch = job.Str("batch") })) return false;
            var id = job.Str("id"); var printer = job.Str("printer");
            try { label = Label(job); }
            catch (Rule e)
            {
                await db.Exec("update printjobs set state='待恢复',dispatch_note=@note,revision=revision+1 where id=@id", new { id, note = e.Message });
                await tx.CommitAsync(stop);
                return true;
            }
            if (routes.Queue(printer) != job.Str("spool") || !await db.Exists("select 1 from printers where name=@printer and available for share", new { printer }))
            {
                await db.Exec("update printjobs set state='待恢复',dispatch_note='队列变更或设备停用，未发送',revision=revision+1 where id=@id", new { id });
                await tx.CommitAsync(stop);
                return true;
            }
            await db.Exec("update printjobs set state='发送中',opened_at=now(),revision=revision+1 where id=@id", new { id });
            await tx.CommitAsync(stop);
        }
        var state = "待核对"; string note;
        try { note = await Send(job.Str("spool"), label, stop); }
        catch (Exception e)
        {
            log.LogWarning("打印任务 {Id} 未取得可靠回执 {Reason}", job.Str("id"), e.GetType().Name);
            state = "待核实"; note = "发送结果未知，请检查原队列并取消未出标部分";
        }
        await using var finish = await source.OpenConnectionAsync(stop);
        await new Db(finish).Exec("""
          update printjobs set state=@state,dispatch_note=@note,revision=revision+1
          where id=@id and state='发送中'
          """, new { id = job.Str("id"), state, note });
        return true;
    }
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try { if (await Dispatch(stop)) continue; }
            catch (Exception e) when (!stop.IsCancellationRequested) { log.LogWarning("打印调度暂不可用 {Reason}", e.GetType().Name); }
            await Task.Delay(1500, stop);
        }
    }
}
