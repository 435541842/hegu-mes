namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

sealed class AlertCenter(NpgsqlDataSource source, RequestWindow requests, bool demo)
{
    long lastScanTicks;
    long missedSince;
    internal void Missed() => Interlocked.CompareExchange(ref missedSince,DateTime.UtcNow.Ticks,0);

    static async Task Append(Db db, long alert, string action, string actor, string note, Guid? operation = null, RolloutIncident? incident = null)
    {
        await db.Exec("""
            insert into ops_alert_events(alert,revision,operation,action,actor,owner,state,active,detail,note)
            select id,revision,@operation::uuid,@action,@actor,owner,state,active,detail,@note from ops_alerts where id=@alert
            """,new { operation, action, actor, note, alert });
        if(incident!=null)await RolloutMonitor.Record(db,alert,incident);
        await NoticeStore.Schedule(db,alert);
    }

    static async Task Lock(Db db) =>
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(current_schema()::text,51039))");

    async Task Detect(NpgsqlConnection conn, Db db, CancellationToken ct, long interruption = 0)
    {
        var facts = JsonNode.Parse(await ReadModels.Operations(conn,ct))!.AsObject();
        var current = OperationSignals.Collect(facts,demo,requests.Snapshot()).ToDictionary(s => s.Code);
        await MonitorSignals.Collect(db,current);
        var health=RecoveryHealth.Load();
        if(health.Issues.Length>0)
            current.Add("dr-health",new("dr-health","容灾恢复保障异常","严重",string.Join(" · ",health.Issues)));
        await FreezeDesk.Collect(db,current);
        var rollout=await RolloutMonitor.Collect(db,demo,current);
        var overdueLaunch=await CutoverFacts.Overdue(db,demo);
        if(overdueLaunch>0)
            current.Add("launch-overdue",new("launch-overdue","投产验收整改待跟进","关注",
                $"{overdueLaunch} 项整改逾期或责任账号失效，请到上线验收核对"));
        var overdue=JsonNode.Parse(await db.Scalar("""
            select coalesce(json_agg(r),'[]')::text from (select c.id,l.name,c.cause from line_cases c
              join lines l on l.id=c.line where c.resumed is null and c.due<=clock_timestamp()) r
            """))!.AsArray();
        foreach (var node in overdue)
        {
            var c=node!.AsObject();
            var code="linecase-"+c.Str("id");
            current.Add(code,new(code,$"停线处置超时 · {c.Str("name")} #{c.Str("id")}","严重",
                c.Str("cause")+" · 请联系现场责任人核查停线处置和复产审批，超时不自动复产"));
        }
        var calls=JsonNode.Parse(await db.Scalar("""
            select coalesce(json_agg(r),'[]')::text from (
              select a.id,l.name,a.station,a.kind from andon_calls a join lines l on l.id=a.line
              where a.state='待响应' and a.due<=clock_timestamp()) r
            """))!.AsArray();
        foreach(var node in calls)
        {
            var a=node!.AsObject();
            var code="andon-"+a.Str("id");
            current.Add(code,new(code,$"安灯响应超时 · {a.Str("name")} #{a.Str("id")}","严重",
                a.Str("station")+" · "+a.Str("kind")+"呼叫尚未响应，请联系现场处理人"));
        }
        if (interruption != 0)
        {
            var from = new DateTime(interruption,DateTimeKind.Utc);
            current.Add("sampling", new("sampling","运维采集中断","严重",
                $"自 {from:yyyy-MM-dd HH:mm:ss} UTC 起曾检测失败，请核对服务日志及数据库可用性",60));
        }
        var open = JsonNode.Parse(await db.Scalar("""
            select coalesce(jsonb_agg(to_jsonb(a)),'[]')::text from ops_alerts a
            where rehearsal=@demo and state<>'已关闭'
            """,new { demo }))!.AsArray();
        foreach (var node in open)
        {
            var a = node!.AsObject();
            var code = a.Str("code");
            var id = (long)a.Num("id");
            var active = current.Remove(code, out var signal);
            var was = a.Flag("active");
            if (was == active)
            {
                if (signal?.HoldSeconds > 0)
                    await db.Exec("""
                        update ops_alerts set hold_until=clock_timestamp()+make_interval(secs=>@seconds)
                        where id=@id and hold_until<clock_timestamp()+interval '45 seconds'
                        """,new { id, seconds = signal.HoldSeconds });
                continue;
            }
            var next = new OperationsAlert(a.Str("state"),a.Str("owner"),was).Detect(active);
            var changed = await db.Exec("""
                update ops_alerts set active=@active, state=@state, revision=revision+1, changed=clock_timestamp(),
                    recovered=case when @active then null else clock_timestamp() end,
                    hold_until=case when @seconds>0 then clock_timestamp()+make_interval(secs=>@seconds) end,
                    detail=@detail
                where id=@id and (@active or hold_until is null or hold_until<=clock_timestamp())
                """,new { id,active,state=next.State,seconds=signal?.HoldSeconds ?? 0,detail=signal?.Detail ?? a.Str("detail") });
            if (changed != 0)
                await Append(db,id,active ? "再次触发" : "信号恢复","系统",active ? "原单继续跟进" : "监测已恢复，仍须人工复核",
                    incident:active ? rollout.GetValueOrDefault(code) : null);
        }
        foreach (var s in current.Values)
        {
            var id = long.Parse(await db.Scalar("""
                insert into ops_alerts(rehearsal,code,title,severity,release,state,active,detail,hold_until)
                values(@demo,@code,@title,@severity,@release,'待认领',true,@detail,
                    case when @seconds>0 then clock_timestamp()+make_interval(secs=>@seconds) end) returning id
                """,new { demo,s.Code,s.Title,s.Severity,release=MesRelease.Version,s.Detail,seconds=s.HoldSeconds }));
            await Append(db,id,"首次触发","系统","自动监测",incident:rollout.GetValueOrDefault(s.Code));
        }
        await RolloutMonitor.Notify(db,demo);
    }

    public async Task Scan(CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var db = new Db(conn);
        await Lock(db);
        var interruption = Interlocked.Read(ref missedSince);
        await Detect(conn,db,ct,interruption);
        await tx.CommitAsync(ct);
        Interlocked.Exchange(ref lastScanTicks,DateTime.UtcNow.Ticks);
        Interlocked.CompareExchange(ref missedSince,0,interruption);
    }

    public async Task<object> Handle(Staff staff, AlertRequest input, CancellationToken ct)
    {
        if (staff.Role != "admin") throw AccessProfile.Denied();
        var actor = staff.Login;
        var note = input.Note?.Trim() ?? "";
        if (input.Id == Guid.Empty || input.Alert < 1 || input.Revision < 1 || note.Length is < 4 or > 300 ||
            note.Any(char.IsControl) || input.Action is not ("认领" or "接管" or "提交处理" or "退回" or "复核关闭"))
            throw new Rule("请核对动作和操作号，并填写 4 至 300 字的处理说明");
        await using var conn = await source.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var db = new Db(conn);
        await Lock(db);
        var args = new { demo,actor,note,input.Id,input.Alert,input.Revision,input.Action };
        var old = await db.One("""
            select e.alert=@alert and e.revision-1=@revision and e.action=@action and e.actor=@actor
                and e.note=@note and a.rehearsal=@demo same, e.revision,e.state
            from ops_alert_events e join ops_alerts a on a.id=e.alert where e.operation=@id
            """,args);
        if (old != null)
        {
            if (!old.Flag("same")) throw new Rule("该操作号已经使用",409);
            return new { revision=old.Int("revision"),state=old.Str("state") };
        }
        // Re-read sources while holding the same lock as the sampler. Persist recovery/relapse
        // even when that observation invalidates the reviewer's previous revision.
        await Detect(conn,db,ct);
        var row = await db.One("""
            select state,owner,active,revision from ops_alerts where id=@alert and rehearsal=@demo for update
            """,args) ?? throw new Rule("告警不存在",404);
        if (row.Num("revision") != input.Revision)
        {
            await tx.CommitAsync(ct);
            throw new Rule("告警已发生变化，请刷新后核对",409);
        }
        var next = new OperationsAlert(row.Str("state"),row.Str("owner"),row.Flag("active")).Handle(actor,input.Action);
        await db.Exec("""
            update ops_alerts set owner=@owner,state=@state,revision=revision+1,changed=clock_timestamp(),
                closed=case when @state='已关闭' then clock_timestamp() end where id=@alert
            """,new { next.Owner,next.State,input.Alert });
        await Append(db,input.Alert,input.Action,actor,note,input.Id);
        await tx.CommitAsync(ct);
        return new { revision=input.Revision+1,state=next.State };
    }

    public async Task<object> Read(Staff staff, string tab, string severity, string q, long before, long alert,
        int older, CancellationToken ct,bool rollout=false)
    {
        if (staff.Role != "admin") throw AccessProfile.Denied();
        if (before < 0 || alert < 0 || older < 0 || q.Length > 60 ||
            tab is not ("未关闭" or "待认领" or "处理中" or "待复核" or "已关闭" or "我的" or "全部") ||
            severity is not ("" or "严重" or "关注")) throw new Rule("请核对查询条件");
        await using var conn = await source.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db = new Db(conn);
        var args = new { demo,tab,severity,q=q.Trim(),before,alert,older,rollout,actor=staff.Login };
        var board = await db.Get("""
            select (select site from group_identity) factory, clock_timestamp() checked,
              (select jsonb_build_object('open',count(*),'unclaimed',count(*) filter(where state='待认领'),
                'review',count(*) filter(where state='待复核'),'critical',count(*) filter(where severity='严重' and active))
                from ops_alerts where rehearsal=@demo and state<>'已关闭' and (not @rollout or code like 'rollout-%')) counts,
              coalesce((select jsonb_agg(r order by id desc) from (
                select id,title,severity,state,owner,active,started,changed,revision
                from ops_alerts where rehearsal=@demo and (not @rollout or code like 'rollout-%') and (@before=0 or id<@before)
                  and (@severity='' or severity=@severity)
                  and (@tab='全部' or state=@tab or @tab='未关闭' and state<>'已关闭'
                     or @tab='我的' and owner=@actor and state<>'已关闭')
                  and (@q='' or strpos(lower(title||' '||owner||' '||code),lower(@q))>0 or id::text=@q)
                order by id desc limit 21) r),'[]') rows
            """,args);
        var ticks = Interlocked.Read(ref lastScanTicks);
        if (ticks > 0) board["sampled"] = new DateTime(ticks,DateTimeKind.Utc);
        board["interrupted"] = Interlocked.Read(ref missedSince) != 0 ||
            ticks > 0 && DateTime.UtcNow.Ticks - ticks > TimeSpan.FromMinutes(1).Ticks;
        var rows = board["rows"]!.AsArray();
        board["more"] = rows.Count > 20;
        if (rows.Count > 20) rows.RemoveAt(20);
        if (alert > 0)
        {
            var detail = await db.One("""
                select a.*,coalesce((select jsonb_agg(h order by revision desc) from (
                    select revision,action,actor,owner,state,active,detail,note,created from ops_alert_events
                    where alert=@alert and (@older=0 or revision<@older) order by revision desc limit 31) h),'[]') history
                from ops_alerts a where id=@alert and rehearsal=@demo
                """,args) ?? throw new Rule("告警不存在",404);
            var history = detail["history"]!.AsArray();
            detail["more"] = history.Count > 30;
            if (history.Count > 30) history.RemoveAt(30);
            board["detail"] = detail;
        }
        if(rollout || alert>0)await RolloutMonitor.Attach(db,rows,board["detail"]?.AsObject());
        return board;
    }
}

sealed class AlertSampler(AlertCenter center, ILogger<AlertSampler> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(stop))
        {
            try { await center.Scan(stop); }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                center.Missed();
                log.LogWarning("运维告警采集未完成 {Failure}",e.GetType().Name);
            }
        }
    }
}
