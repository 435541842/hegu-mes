namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

sealed class Printing(Db db, PrintRoutes routes) : IPrinting
{
    public async Task ValidateLine(int line, string[] devices, string printer, string backup)
    {
        if (printer == backup) throw new Rule("主机和备用机须不同");
        await db.Get("select id from lines where id=@line for update", new { line });
        if (await db.Exists("select 1 from device_faults where line=@line and closed is null and not(device=any(@devices))", new { line, devices }))
            throw new Rule("请先处理设备故障再删除工位");
        if (await db.Exists("select 1 from terminals where line=@line and (active or expires>now()) and not(device=any(@devices))", new { line, devices }))
            throw new Rule("请先解除已配对或待配对设备，再删除工位");
        foreach (var name in new[] { printer, backup }.Order())
        {
            if (!await db.Exists("select 1 from printers where name=@name and (exclusive_line is null or exclusive_line=@line) for share", new { line, name }))
                throw new Rule($"打印机 {name} 未登记或由其他产线独享");
        }
    }

    public async Task<string> Save(JsonObject p)
    {
        var name = p.Need("name");
        var note = p.Need("note");
        int? owner = p.Str("exclusive") == "" || p.Str("exclusive") == "0" ? null : p.Int("exclusive");
        if (p.Str("available").ToLowerInvariant() is not ("true" or "false")) throw new Rule("请选择设备状态");
        bool available = p.Flag("available");
        if (p.Str("revision") == "")
        {
            await db.Exec("insert into printers(name,exclusive_line,available) values(@name,@owner,@available)", new { name, owner, available });
        }
        else
        {
            var revision = p.Int("revision");
            await db.Get("select name from printers where name=@name and revision=@revision for update", new { name, revision });
            if (owner != null && await db.Exists("""
              select 1 from lines where id<>@owner and @name in
              (coalesce(config->>'printer','包装区 01'),coalesce(config->>'backup','包装区 02'))
              union all select 1 from batches b join orders o on o.code=b.wo where o.line<>@owner
              and (b.state<>'已放行' or exists(select 1 from printjobs j where j.batch=b.code and j.state not in ('已核对','已取消')))
              and @name in (coalesce(b.config->>'printer','包装区 01'),coalesce(b.config->>'backup','包装区 02'))
              """, new { owner, name })) throw new Rule("其他产线或未完成批次正在使用此打印机");
            await db.Exec("update printers set exclusive_line=@owner,available=@available,revision=revision+1 where name=@name", new { owner, name, available });
        }
        return $"{name} · {(owner == null ? "共用" : owner + " 号线独享")} · {(available ? "可用" : "停用")} · {note}";
    }

    async Task<string?> Route(string batch, string? avoid = null)
    {
        var row = await db.Get("""
          select o.line,coalesce(b.config->>'printer','包装区 01') as main,
            coalesce(b.config->>'backup','包装区 02') as backup
          from batches b join orders o on o.code=b.wo where b.code=@batch
          """, new { batch });
        foreach (var name in new[] { row.Str("main"), row.Str("backup") })
        {
            if (name != avoid && await db.Exists("select 1 from printers where name=@name and available and (exclusive_line is null or exclusive_line=@line) for share", new { name, line = row.Int("line") }))
                return name;
        }
        return null;
    }

    public async Task Queue(string batch, string id, int count, string? origin = null, string? avoid = null)
    {
        var printer = await Route(batch, avoid);
        var spool = routes.Queue(printer);
        await db.Exec("""
          insert into printjobs(id,batch,printer,qty,state,origin,spool)
          values(@id,@batch,@printer,@count,@state,@origin,@spool)
          """, new { id, batch, printer = printer ?? "未分配", count, state = printer == null ? "待恢复" : spool == null ? "待打印" : "待发送", origin, spool });
    }

    public async Task<string> Trial(Staff staff, JsonObject p, JsonObject result, bool finish)
    {
        var printer = p.Need("printer"); var revision = p.Int("revision"); var actor = staff.Login;
        if (!await db.Exists("select 1 from printers where name=@printer and available and revision=@revision for share", new { printer, revision }))
            throw new Rule("打印机已停用或配置已变，请刷新", 409);
        if (!finish)
        {
            var token = "MES-TEST-" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));
            await db.Exec("insert into printer_trials(id,printer,revision,actor,token) values(@id,@printer,@revision,@actor,@token)",
                new { id = p.Need("id"), printer, revision, actor, token });
            result["token"] = token; return printer + " · 生成试打二维码";
        }
        var trial = p.Need("trial");
        var record = await db.Get("""
          select token from printer_trials where id=@trial and actor=@actor and printer=@printer and revision=@revision
          and finished is null and started>now()-interval '15 minutes' for update
          """, new { trial, actor, printer, revision });
        if (p.Str("passed") is not ("true" or "false")) throw new Rule("请选择试打结果");
        bool passed = p.Flag("passed");
        if (passed && p.Need("scan") != record.Str("token")) throw new Rule("回扫不匹配，请核对试打标签");
        var note = passed ? "回扫匹配" : p.Need("note");
        await db.Exec("update printer_trials set finished=now(),passed=@passed,note=@note where id=@trial", new { trial, passed, note });
        return $"{printer} · {trial} · {(passed ? "通过" : "失败")} · {note}";
    }

    public async Task<string> Process(JsonObject p, string action)
    {
        var batch = p.Need("batch");
        var job = p.Need("job");
        var j = await db.Get("select * from printjobs where batch=@batch and id=@job and state in ('待打印','待恢复','待核实','待核对') for update", new { batch, job });
        var revision = p.Str("revision") == "" ? 1 : p.Int("revision");
        var task = new PrintJob(j.Str("state"), j.Int("revision"), j.Int("qty"));
        task.CheckAction(action, revision);
        if (action == "reroute")
        {
            var next = await Route(batch, j.Str("printer")) ?? throw new Rule("没有可用的其他打印机，请先恢复设备");
            var note = $"{job} · {j.Str("printer")} → {next} · {p.Need("note")}";
            if (j.Str("opened_at") != "" && routes.Queue(next) != null)
                throw new Rule("已打开的手动打印任务请先核实实物，按缺额补打");
            var spool = routes.Queue(next);
            await db.Exec("update printjobs set printer=@next,state=@state,spool=@spool,dispatch_note=null,revision=revision+1 where id=@job", new { job, next, spool, state = spool == null ? "待打印" : "待发送" });
            return note;
        }
        if (action == "printcheck")
        {
            var name = j.Str("printer");
            if (!await db.Exists("""
              select 1 from printers p join batches b on b.code=@batch join orders o on o.code=b.wo
              where p.name=@name and p.available and (p.exclusive_line is null or p.exclusive_line=o.line) for share of p
              """, new { name, batch })) throw new Rule("打印机已停用，请核实是否已出标后再改派");
            await db.Exec("update printjobs set opened_at=now() where id=@job", new { job });
            return $"{job} · {name} · 打开打印对话框，未确认出标";
        }
        var n = p.Str("qty") == "0" ? 0 : p.Int("qty");
        var evidence = task.NeedsEvidence(n) ? " · " + p.Need("note") : "";
        await db.Exec("update printjobs set state='已核对',actual=@n where id=@job", new { job, n });
        if (n < j.Int("qty") && !await db.Exists("select 1 from recalls where batch=@batch and status<>'已排除'", new { batch })) await Queue(batch, p.Need("id"), j.Int("qty") - n, job, j.Str("printer"));
        return job + " · " + j.Str("printer") + evidence;
    }
}
