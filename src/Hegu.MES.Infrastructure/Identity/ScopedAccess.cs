namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

static class ScopedAccess
{
    static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);
    public static async Task<AccessProfile> Load(Db db, Staff staff)
    {
        var json = await db.Scalar("select to_jsonb(p)::text from current_access p where login=@login and revision::text=@version",
          new { login = staff.Login, version = staff.Version });
        if (json == "") throw AccessProfile.Denied();
        var profile = JsonSerializer.Deserialize<AccessProfile>(json, Wire)!;
        var plant = new[] { "原料库", "冷库", "包材库" }.All(profile.Zones.Contains) &&
            !await db.Exists("select 1 from lines where not (id=any(@lines))", new { lines = profile.Lines });
        if (plant) return profile;
        var roles = profile.Roles.Select(role =>
        {
            var menus = role.Menus.Except(AccessPolicy.Global).ToArray();
            var actions = role.Actions.Where(code => AccessPolicy.Rules.Any(r => r.Code == code && menus.Contains(r.Menu))).ToArray();
            return role with { Menus = menus, Actions = actions };
        }).Where(role => role.Menus.Length > 0).ToArray();
        return profile with { Roles = roles };
    }

    public static async Task Demand(NpgsqlDataSource pool, Staff staff, string[] menus, string? action, CancellationToken ct)
    {
        await using var conn = await pool.OpenConnectionAsync(ct);
        var profile = await Load(new Db(conn, ct), staff);
        if (!profile.Roles.Any(r => r.Menus.Intersect(menus).Any())) throw AccessProfile.Denied();
        if (action != null) profile.Authorize(action, DateTimeOffset.UtcNow);
    }

    public static async Task Transfer(Db db, Staff staff, string kind)
    {
        if (staff.Role == "custom") (await Load(db, staff)).Authorize(kind == "业务导入" ? "importTask" : "exportTask", DateTimeOffset.UtcNow);
    }

    // Never trust a client-supplied line, warehouse or lot for an existing resource.
    public static async Task<RoleGrant> Check(Db db, Staff staff, string action, JsonObject body)
    {
        var access = await Load(db, staff);
        var right = access.Authorize(AccessPolicy.Parent(action), DateTimeOffset.UtcNow);
        var menu = AccessPolicy.Rules.Single(r => r.Code == AccessPolicy.Parent(action)).Menu;
        if(action=="energyPost")access.Authorize("costPool",DateTimeOffset.UtcNow);
        if(menu=="qms")
        {
            if(!await db.Exists("""
                select 1 from q_board where stage=@stage and target=@target and (line=any(@lines) or zone=any(@zones))
                """,new {stage=body.Need("stage"),target=body.Need("target"),lines=access.Lines,zones=access.Zones}))
                throw AccessProfile.Denied();
            return right;
        }
        if (action=="oeeSave" && body.Str("source")=="联网采集" && !access.Roles.Any(r=>r.Menus.Contains("telemetry")))throw AccessProfile.Denied();
        if (menu is "equipment" or "oee" or "telemetry")
        {
            if(action=="machineSave" && !access.Lines.Contains(body.Int("line"))) throw AccessProfile.Denied();
            if((action!="machineSave" || body.Num("revision")!=0) &&
               !await db.Exists("select 1 from machines where code=@machine and line=any(@lines) for update",
                 new {machine=body.Need("machine"),lines=access.Lines}))throw AccessProfile.Denied();
            return right;
        }
        if (menu == "incoming")
        {
            if (!await db.Exists("select 1 from lots where code=@lot and zone=any(@zones) for update",
              new { lot = body.Need("lot"), zones = access.Zones })) throw AccessProfile.Denied();
            return right;
        }
        if (menu == "purchase")
        {
            var zone = action == "poCreate" ? body.Need("zone") :
                await db.Scalar("select zone from purchase_orders where code=@po for update", new { po = body.Need("po") });
            if ((body.Str("offer") != "" && !access.Roles.Any(r => r.Menus.Contains("sourcing"))) || !access.Zones.Contains(zone) || (body.Str("needDay") != "" && !access.Roles.Any(r => r.Menus.Contains("planning"))))
                throw AccessProfile.Denied();
            return right;
        }
        if (AccessPolicy.Global.Contains(menu)) return right;
        if (menu == "scanner")
        {
            if (!access.Lines.Contains(body.Int("line")) || body.Str("batch") != "" || body.Str("lot") != "" || body.Str("wo") != "") throw AccessProfile.Denied();
            return right;
        }
        var batch = body.Str("batch"); var wo = body.Str("wo"); var lot = body.Str("lot");
        var scope = new { batch, wo, lot, lines = access.Lines, zones = access.Zones };
        if (action == "order")
        {
            if (!access.Lines.Contains(body.Int("line")) || wo != "" || batch != "") throw AccessProfile.Denied();
        }
        else if (action == "start")
        {
            if (batch != "" || !await db.Exists("select 1 from orders where code=@wo and line=any(@lines) for update", scope))
                throw AccessProfile.Denied();
        }
        else if (action is "move" or "count" or "review" or "freeze" or "receive")
        {
            if (batch != "" || wo != "") throw AccessProfile.Denied();
        }
        else if (!await db.Exists("""
            select 1 from batches b join orders o on o.code=b.wo
            where b.code=@batch and o.line=any(@lines) for update of b
            """, scope)) throw AccessProfile.Denied();

        if (action is "move" or "stageWip" or "receive")
        {
            var dest = body.Str("zone");
            if (action == "receive") dest = WarehousePolicy.Zone(dest, await db.Scalar("select kind from materials where code=@code", new { code = body.Need("material") }));
            if (!access.Zones.Contains(dest)) throw AccessProfile.Denied();
        }

        if (action is "sync" or "hold" or "settle" or "reconcile" || (action == "report" && body.Str("grant") != ""))
            lot = await db.Scalar("select a.lot from grants g join allocations a on g.allocation=a.id where g.id=@grant and a.batch=@batch", new { batch, grant = body.Need("grant") });
        if (action == "undoFeed")
            lot = await db.Scalar("select lot from events where id=@id and batch=@batch", new { batch, id = body.Need("original") });

        if (action != "receive" && (lot != "" || action is "feed" or "issue" or "return" or "correct" or "handover" or "reserve" or "review" or "move" or "freeze" or "count" or "remainder" or "undoFeed" or "sync" or "reconcile" or "settle" or "hold" or "releaseWip"))
        {
            if (!await db.Exists("select 1 from lots where code=@lot and zone=any(@zones) for share", new { lot, zones = access.Zones }))
                throw AccessProfile.Denied();
        }
        if (action=="freeze" && !body.Flag("value") && await db.Exists("""
            select 1 from stop_orders s join stop_tasks t on s.id=t.ticket join lots m on m.code=t.material_lot
            where s.lot=@lot and s.released is null and (not t.line=any(@lines) or not m.zone=any(@zones))
            """,scope)) throw AccessProfile.Denied();
        if (action == "reserve" && right.Until != null)
            await db.Exec("select set_config('mes.access_until',@until,true)", new { until = right.Until.Value.ToString("O") });
        return right;
    }

    // Absence from a filtered workspace never proves closure. Only return
    // matching local records. Do not reveal the owner or other grant details.
    internal static async Task<JsonObject> ClosedGrants(NpgsqlDataSource pool, Staff staff,
        TerminalIdentity terminal, bool demo, JsonObject body, CancellationToken ct)
    {
        if (body["records"] is not JsonArray records || records.Count is < 1 or > 200 ||
            records.Any(r => r is not JsonObject) || !Guid.TryParse(terminal.Browser, out _))
            throw new Rule("请提交本机待核账记录，每次最多 200 条");
        await using var conn = await pool.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var db = new Db(conn, ct);
        if (!await staff.Valid(db, demo, true)) throw new Rule("账号状态已变更，请重新登录", 401);
        var scoped = staff.Role == "custom";
        AccessProfile? profile = null;
        RoleGrant? permission = null;
        if (scoped)
        {
            profile = await Load(db, staff);
            permission = profile.Authorize("reconcile", DateTimeOffset.UtcNow);
        }
        else if (staff.Role != "admin" && !(staff.Role == "leader" &&
            (staff.IsDemo ? await db.Exists("select 1 from settings where id=1 and supervisor_enabled for share") : staff.Emergency)))
            throw AccessProfile.Denied();
        var result = await db.Get("""
            select coalesce(json_agg(r.ordinality-1),'[]') as closed
            from jsonb_array_elements(@records::jsonb) with ordinality r(item,ordinality)
            join grants g on g.id=r.item->>'grant' and g.owner_login=r.item->>'user'
            join allocations a on a.id=g.allocation and a.batch=r.item->>'batch' and a.device=r.item->>'device'
            join lots l on l.code=a.lot
            join batches b on b.code=a.batch join orders o on o.code=b.wo
            where not g.active and g.terminal=@browser
              and (r.item->>'action'='report' or a.lot=r.item->>'lot')
              and (not @scoped or (o.line=any(@lines) and l.zone=any(@zones)))
              and (exists(select 1 from terminals t where t.line=o.line and t.device=a.device
                     and t.active and t.terminal=@browser and t.proof=@proof)
                   or (@demo and not exists(select 1 from terminals t where t.line=o.line)))
            """, new { records = records.ToJsonString(), browser = terminal.Browser, proof = terminal.Proof,
                scoped, demo, lines = profile?.Lines ?? [], zones = profile?.Zones ?? [] });
        if (permission?.Until <= DateTimeOffset.UtcNow) throw AccessProfile.Denied();
        await tx.CommitAsync(ct);
        return result;
    }

    public static async Task<JsonObject> State(NpgsqlDataSource source, Staff staff, string terminal, string proof, CancellationToken ct, BatchWindow? window = null)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var db = new Db(conn, ct);
        var profile = await Load(db, staff);
        var now = DateTimeOffset.UtcNow;
        var activeRoles = profile.Roles.Where(r => r.Until == null || r.Until > now).ToArray();
        var menus = activeRoles.SelectMany(r => r.Menus).Distinct().ToArray();
        var actions = AccessPolicy.Rules.Where(rule =>
            (!rule.Emergency || profile.Emergency && profile.Supervisor) &&
            activeRoles.Any(r => r.Actions.Contains(rule.Code) && r.Menus.Contains(rule.Menu) && rule.Roles.Contains(r.Template)))
            .Select(rule => rule.Code).Distinct().ToArray();
        var needLines = menus.Any(x => x is "home" or "orders" or "planning" or "feed" or "print" or "reports" or "ship" or "qc" or "config" or "scanner" or "shifts" or "daily" or "screen" or "recalls" or "trace") || actions.Any(x => x is "issue" or "return" or "remainder" or "stageWip");
        var lines = needLines ? profile.Lines : Array.Empty<int>();
        var zones = profile.Zones;
        var stock = menus.Any(x => x is "stock" or "supplier" or "ledger" or "screen");
        var feed = menus.Contains("feed");
        var qc = menus.Contains("qc");
        var prefix = window == null ? """
          with assigned as (
            select o.* from orders o where line=any(@lines) order by (state='生产中') desc,day desc,code desc limit 1000
          )
          """ : window.Prefix(true) + BatchWindow.Orders(true);
        var result = await db.Get(prefix + $"""
          , work as (
            select b.*, (select status from recalls where batch=b.code and status<>'已排除') recall,w.lot wip_lot from {(window == null ? "batches" : "working")} b join assigned o on o.code=b.wo
            left join wip_lots w on w.batch=b.code and exists(select 1 from lots l where l.code=w.lot and zone=any(@zones))
          ), visible_grants as (
            select g.id,g.allocation,g.expires,g.qty,g.blocked,g.owner_login,g.issued,
                   g.terminal=@terminal as local,exists(select 1 from grant_cutoffs c where c.grant_id=g.id) cutoff
            from grants g join allocations a on a.id=g.allocation join work w on w.code=a.batch
            join lots l on l.code=a.lot and l.zone=any(@zones)
            where @feed and g.active and (g.owner_login=@login or @supervise)
          ), inventory as (
            select l.* from lots l where l.zone=any(@zones) and
             (@stock or (@feed and exists(select 1 from allocations a join work w on w.code=a.batch where a.lot=l.code and a.qty>0)))
          ), picks as (
            select a.* from allocations a join work w on w.code=a.batch
            where ((@feed or @picking) and exists(select 1 from inventory l where l.code=a.lot))
               or exists(select 1 from visible_grants g where g.allocation=a.id)
          )
          select current_date today,now() now,false partial,gen_random_uuid() cursor,
           {(window == null ? "" : "(select info from page_info) as \"batchPage\",")}
           (select json_agg(l order by id) from lines l where id=any(@lines)) as lines,
           (select json_agg(t) from (select line,device,active,true as local from terminals
              where line=any(@lines) and active and terminal=@terminal and proof=@proof) t) terminals,
           (select json_agg(f) from device_faults f where @feed and line=any(@lines) and closed is null) faults,
           (select json_agg(o order by o.day desc,o.code desc) from assigned o) orders,
           (select json_agg(w order by w.started desc,w.code desc) from work w) batches,
           (select json_agg(p) from products p where p.code in (select product from assigned) or @orders) products,
           (select json_agg(m) from materials m where @stock or @base or m.code in (select material from inventory)) materials,
           (select json_agg(l) from (select i.*,upstream_frozen(i.code) upstream,
              exists(select 1 from wip_lots v join batches b on b.code=v.batch where v.lot=i.code and b.state<>'已放行') wip_pending
              from inventory i order by exists(select 1 from picks a where a.lot=i.code and a.qty>0) desc,expires,code limit 1000) l) lots,
           (select json_agg(a) from picks a) allocations,
           (select json_agg(g) from visible_grants g) grants,
           (select json_agg(r) from reports r join work w on w.code=r.batch where (@feed or @reports) and not r.voided) reports,
           (select json_agg(c) from inspection_history c join work w on w.code=c.batch where @feed or @qc) checks,
           (select json_agg(c) from count_history c join inventory l on l.code=c.lot where @review and c.status='待确认') counts,
           (select json_agg(e) from (select i.id,i.batch,i.lot,i.source_device device from active_inputs i join picks a
             on a.batch=i.batch and a.lot=i.lot and a.device=i.source_device where @undo limit 500) e) inputs,
           (select offline_minutes from settings where id=1) minutes
          """, new { before = window?.Before ?? "", search = window?.Search ?? "", status = window?.Status ?? "", lines, zones, reports = menus.Contains("reports"), @base = menus.Contains("base"), picking = actions.Any(a => a is "issue" or "return" or "remainder"), undo = actions.Contains("undoFeed"), login = staff.Login, terminal, proof, stock, feed, qc, review = actions.Contains("review"), orders = menus.Any(x => x is "orders" or "base" or "planning"), supervise = actions.Contains("reconcile") });
        if (menus.Contains("print"))
            result["jobs"] = (await db.Get("""
              select json_agg(t) jobs from (select j.* from printjobs j join batches b on b.code=j.batch
              join orders o on o.code=b.wo where o.line=any(@lines) order by j.at desc limit 500) t
              """, new { lines }))["jobs"]?.DeepClone();
        var sections = new HashSet<string>();
        if (menus.Contains("config")) sections.UnionWith(["policy", "terminals", "schedules", "faults", "trials", "printers"]);
        if (menus.Contains("print")) sections.Add("printers");
        if (menus.Contains("scanner")) sections.Add("scanners");
        if (menus.Contains("base")) sections.Add("partners");
        if (menus.Contains("recalls")) sections.Add("shipments");
        if (menus.Contains("logs")) sections.Add("events");
        if (menus.Contains("screen")) sections.Add("jobs");
        if (sections.Count > 0)
        {
            var sql = string.Join(",", Queries.Sections.Where(x => sections.Contains(x.Key)).Select(x => x.Query + " as " + x.Key));
            var extra = await db.Get("select " + sql, new { admin = menus.Contains("config"), terminal, proof, recent = 100 });
            foreach (var (key, value) in extra) result[key] = value?.DeepClone();
        }
        result["access"] = JsonSerializer.SerializeToNode(new { menus, actions, profile.Post, profile.Department, profile.Zones, roles = profile.Roles }, Wire);
        return result;
    }
}
