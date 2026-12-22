namespace Hegu.MES.Infrastructure;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

static class Terminals
{
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static async Task<(JsonObject result, string? token)> Manage(Db db, Staff staff, JsonObject p, string browser)
    {
        var mode = p.Need("mode");
        if (mode == "activate")
        {
            var terminal = browser;
            if (!Guid.TryParse(terminal, out _)) throw new Rule("缺少有效浏览器标识");
            var key = Hash(p.Need("code").ToUpperInvariant());
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var data = await db.Scalar("""
              update terminals set enrollment=null,expires=null,proof=@hash,terminal=@terminal,active=true,
              updated=now(),revision=revision+1 where enrollment=@key and expires>now() and not active
              returning json_build_object('line',line,'device',device)::text
              """, new { hash = Hash(token), terminal, key });
            if (data == "") throw new Rule("配对码无效、已使用或已过期");
            var found = JsonNode.Parse(data)!.AsObject();
            await People.Audit(db, staff, "activate", $"{found.Int("line")} 号线 · {found.Str("device")} 终端激活");
            return (found, token);
        }
        if (staff.Role != "admin") throw new Rule("仅管理员可登记设备", 403);
        var line = p.Int("line"); var device = p.Need("target"); var reason = p.Need("note");
        var config = await db.Get("select config from lines where id=@line for update", new { line });
        var current = await db.One("select active,revision from terminals where line=@line and device=@device for update", new { line, device });
        if ((current?.Str("revision") ?? "") != p.Str("revision")) throw new Rule("登记状态已变化，请刷新", 409);
        var description = $"{line} 号线 · {device} · {reason}";
        if (mode == "revoke")
        {
            if (current == null) throw new Rule("未找到登记记录");
            await db.Exec("""
             update terminals set active=false,terminal=null,proof=null,enrollment=null,expires=null,
             updated=now(),revision=revision+1 where line=@line and device=@device
             """, new { line, device });
            await db.Exec("""
             update grants set blocked=true where active and allocation in
             (select a.id from allocations a join batches b on b.code=a.batch join orders o on o.code=b.wo
              where o.line=@line and a.device=@device)
             """, new { line, device });
            await People.Audit(db, staff, "revoke", description);
            return (new JsonObject { ["ok"] = true }, null);
        }
        if (mode != "enroll" || current?.Flag("active") == true) throw new Rule("设备已绑定，请先解除");
        if (!LinePolicy.Devices(config["config"]!["stations"]!.ToString()).Contains(device)) throw new Rule("设备不在该产线工位配置中");
        if (await db.Exists("""
            select 1 from grants g join allocations a on a.id=g.allocation join batches b on b.code=a.batch
            join orders o on o.code=b.wo where o.line=@line and a.device=@device and g.active
            """, new { line, device })) throw new Rule("设备还有离线预留，请先交账或核账");
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        await db.Exec("""
          insert into terminals(line,device,enrollment,expires) values(@line,@device,@digest,now()+interval '10 minutes')
          on conflict(line,device) do update set enrollment=excluded.enrollment,expires=excluded.expires,
          updated=now(),revision=terminals.revision+1
          """, new { line, device, digest = Hash(code) });
        await People.Audit(db, staff, "enroll", description);
        return (new JsonObject { ["code"] = code }, null);
    }

    public static async Task Available(Db db, int line, string device)
    {
        if (await db.Exists("select 1 from device_faults where line=@line and device=@device and closed is null", new { line, device }))
            throw new Rule("该设备已停用，请先核账、交接或登记恢复");
    }

    public static async Task Fault(Db db, Staff staff, JsonObject p, bool restore)
    {
        var line = p.Int("line"); var device = p.Need("target"); var id = p.Need("id");
        var cfg = await db.Get("select config from lines where id=@line for update", new { line });
        var args = new { line, device };
        const string grants = """
          from allocations a join batches b on b.code=a.batch join orders o on o.code=b.wo
          where a.device=@device and o.line=@line and g.allocation=a.id and g.active
          """;
        if (restore)
        {
            if (await db.Exists("select 1 from grants g where exists(select 1 " + grants + ")", args))
                throw new Rule("仍有未交账授权，请先由主管核账");
            if (await db.Exec("""
                update device_faults set closed=now(),closed_by=@actor
                where line=@line and device=@device and id=@fault and closed is null
                """, new { line, device, actor = staff.Login, fault = p.Need("fault") }) != 1)
                throw new Rule("设备故障记录已变化", 409);
        }
        else
        {
            if (!LinePolicy.Devices(cfg["config"]!["stations"]!.ToString()).Contains(device)) throw new Rule("工位设备不存在");
            await db.Exec("""
              insert into device_faults(id,line,device,reason,actor) values(@id,@line,@device,@note,@actor)
              """, new { id, line, device, note = p.Need("note"), actor = staff.Login });
            await db.Exec("update grants g set blocked=true " + grants, args);
        }
    }

    public static async Task<string> ScanTrial(Db db, Staff staff, JsonObject p, JsonObject response, bool finish)
    {
        var line = p.Int("line"); var device = p.Need("device"); var actor = staff.Login;
        var row = await db.Get("select revision from terminals where line=@line and device=@device and active", new { line, device });
        var revision = row.Int("revision");
        if (!finish)
        {
            var mode = p.Need("mode");
            if (mode is not ("扫码枪" or "相机")) throw new Rule("请选择扫码枪或相机");
            var expected = p.Str("reference");
            if (expected == "") expected = "MES-SCAN-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
            else if (!await db.Exists("select 1 from lots where code=@expected", new { expected })) throw new Rule("样本物料批号不存在");
            await db.Exec("""
              insert into scanner_trials(id,line,device,terminal_revision,actor,mode,expected,started)
              values(@id,@line,@device,@revision,@actor,@mode,@expected,clock_timestamp())
              """, new { id = p.Need("id"), line, device, revision, actor, mode, expected });
            response["expected"] = expected;
            return $"{line} 号线 · {device} · {mode}联调";
        }
        var trial = p.Need("trial");
        var test = await db.Get("""
          select expected,mode from scanner_trials s where id=@trial and actor=@actor and line=@line and device=@device
          and terminal_revision=@revision and finished is null and started>now()-interval '15 minutes'
          and not exists(select 1 from device_faults f where f.line=@line and f.device=@device and f.closed>=s.started)
          and not exists(select 1 from scanner_trials t where t.line=@line and t.device=@device and t.started>s.started)
          for update
          """, new { trial, actor, line, device, revision });
        var scan = p.Str("scan");
        var passed = scan != "" && scan == test.Str("expected");
        var note = passed ? "回扫一致" : scan != "" ? "批号不匹配" : p.Need("note");
        await db.Exec("update scanner_trials set passed=@passed,note=@note,finished=clock_timestamp() where id=@trial", new { trial, passed, note });
        response["passed"] = passed;
        return $"{line} 号线 · {device} · {test.Str("mode")} · {(passed ? "通过" : "失败")} · {note}";
    }

    public static async Task Check(Db db, Staff staff, TerminalIdentity client, string action, JsonObject p)
    {
        var scanner = action is "scannerStart" or "scannerFinish";
        var shift = scanner || action is "shiftSubmit" or "shiftAccept";
        if (!shift && action is not ("feed" or "reserve" or "report" or "confirm" or "pack" or "label" or "sync" or "hold" or "settle" or "print" or "printcheck" or "printed" or "reroute")) return;
        var device = p.Need("device");
        var data = shift
            ? await db.Get("select id from lines where id=@line for share", new { line = p.Int("line") })
            : await db.Get("""
          select l.id from batches b join orders o on o.code=b.wo join lines l on l.id=o.line
          where b.code=@batch for share of l
          """, new { batch = p.Need("batch") });
        var line = data.Int("id");
        await Available(db, line, device);
        // Built-in demo identities may simulate scanners only on lines never enrolled.
        if (!scanner && staff.IsDemo && !await db.Exists("select 1 from terminals where line=@line", new { line })) return;
        var terminal = client.Browser;
        if (terminal == "" || terminal != p.Str("terminal") || !await db.Exists("""
          select 1 from terminals where line=@line and device=@device and active and terminal=@terminal and proof=@proof
          """ + (scanner ? " for update" : " for share"), new { line, device, terminal, proof = client.Proof })) throw new Rule("请使用此产线已配对的工位设备", 403);
    }
}
