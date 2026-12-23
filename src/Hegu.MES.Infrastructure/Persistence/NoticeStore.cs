namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed class NoticeStore(NpgsqlDataSource source, NoticeChannels channels, bool demo)
{
    static readonly JsonSerializerOptions Wire = JsonSerializerOptions.Web;
    static Task<int> Lock(Db db) =>
        db.Exec("select pg_advisory_xact_lock(hashtextextended(current_schema()::text,51039))");

    async Task<NoticeRoute[]> Routes(Db db)
    {
        var users=JsonNode.Parse(await db.Scalar("""
            select coalesce(jsonb_agg(jsonb_build_object('key','@'||login,'channel','站内信','stamp',revision::text)),'[]')::text
            from users where enabled and role_key='admin' and not (@demo and login='admin')
            """,new {demo}))!.Deserialize<NoticeRoute[]>(Wire)!;
        var result=users.Concat(channels.Routes).ToList();
        if(demo)result.Add(new("@admin","站内信","demo"));
        return result.OrderBy(r=>r.Key).ToArray();
    }

    public async Task<object> Read(Staff user,string status,long alert,long before,long job,CancellationToken ct)
    {
        if(user.Role!="admin")throw AccessProfile.Denied();
        if(status is not ("" or "已受理" or "待发送" or "发送中" or "待重试" or "已失败" or "已取消") ||
            alert<0 || before<0 || job<0)throw new Rule("请核对发送记录过滤条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn);
        var args=new {demo,status,alert,before,job};
        var data=await db.Get("""
            select (select site from group_identity) factory,
              coalesce((select jsonb_agg(r) from (select severity,revision,spec,created,actor from notify_current
                where rehearsal=@demo) r),'[]') rules,
              coalesce((select jsonb_agg(r order by seq desc) from (
                select seq,id,alert,event,policy,severity,stage,channel,target,shift,state,attempts,body,
                  due,updated,next_at,message from notify_queue where rehearsal=@demo
                and (@status='' or state=@status) and (@alert=0 or alert=@alert)
                and (@before=0 or seq<@before) order by seq desc limit 21) r),'[]') rows,
              coalesce((select jsonb_agg(h order by seq desc) from (
                select h.seq,h.attempt,h.actor,h.state,h.message,h.created from notify_history h
                join notify_queue q on q.seq=h.job where q.rehearsal=@demo and h.job=@job
                order by h.seq desc limit 50) h),'[]') history,
              (select count(*) from notify_queue where rehearsal=@demo and state='已失败') failures
            """,args);
        var rows=data["rows"]!.AsArray();
        data["more"]=rows.Count>20;
        if(rows.Count>20)rows.RemoveAt(20);
        data["targets"]=JsonSerializer.SerializeToNode((await Routes(db)).Select(t=>new{t.Key,t.Channel}),Wire);
        data["invalid"]=channels.Invalid;
        data["fields"]=JsonSerializer.SerializeToNode(NotifyPolicy.Fields);
        return data;
    }

    public async Task<object> Publish(Staff user,PublishNotice input,CancellationToken ct)
    {
        if(user.Role!="admin")throw AccessProfile.Denied();
        var spec=input.Spec;
        if(input.Id==Guid.Empty || input.Severity is not ("严重" or "关注") || input.Revision<0 ||
            spec?.Levels is not {Length:>=1 and <=3} || spec.Levels.Any(l=>l==null))
            throw new Rule("请核对策略、等级和版本");
        NotifyPolicy.Validate(spec.Template,spec.Levels.Select(l=>l.Minutes).ToArray());
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn);
        await Lock(db);
        var args=new {demo,input.Id,input.Severity,input.Revision,user.Login,spec.Enabled,spec=JsonSerializer.Serialize(spec,Wire)};
        var old=await db.One("""
            select actor=@login and severity=@severity and rehearsal=@demo and revision-1=@revision and spec=@spec::jsonb same
              from notify_rules where operation=@id
            """,args);
        if(old!=null)
        {
            if(!old.Flag("same"))throw new Rule("操作号已使用",409);
            return new {revision=input.Revision+1};
        }
        var revision=int.Parse(await db.Scalar("""
            select coalesce(max(revision),0) from notify_rules where severity=@severity and rehearsal=@demo
            """,args));
        if(revision!=input.Revision)throw new Rule("通知策略已被修改，请刷新",409);
        var available=(await Routes(db)).ToDictionary(r=>r.Key);
        var selected=new Dictionary<string,NoticeRoute>();
        foreach(var l in spec.Levels)
        foreach(var group in new[]{l.Day,l.Night})
        {
            if(group==null || group.Length>12 || group.Distinct().Count()!=group.Length ||
                group.Any(k=>string.IsNullOrWhiteSpace(k)||k.Length>48) || spec.Enabled && group.Length==0)
                throw new Rule("每一级白班和夜班须分别指定 1 至 12 个不同接收目标");
            if(!spec.Enabled)continue;
            foreach(var key in group)
                selected[key]=available.GetValueOrDefault(key)??throw new Rule("接收目标已失效，请刷新重选",409);
        }
        await db.Exec("""
            insert into notify_rules(rehearsal,severity,revision,operation,actor,enabled,spec,routes)
            values(@demo,@severity,@rev,@id,@login,@enabled,@spec::jsonb,@routes::jsonb)
            """,new{demo,input.Severity,rev=revision+1,input.Id,user.Login,spec.Enabled,args.spec,
                routes=JsonSerializer.Serialize(selected,Wire)});
        await db.Exec("""
            update notify_queue set state='已取消',message='策略已换版',updated=clock_timestamp()
            where rehearsal=@demo and severity=@severity and state in ('待发送','待重试')
            """,args);
        await tx.CommitAsync(ct);
        return new { revision=revision+1 };
    }

    // Runs inside the alert transaction. Fan-out is bounded to 3 stages x 12 recipients.
    internal static async Task Schedule(Db db,long alert)
    {
        if(await db.Exists("""
            select 1 from ops_alerts where id=@alert and active and revision>1 and (code like 'stop-%' or code like 'linecase-%' or code like 'andon-%'
              or (code like 'rollout-%' and not notice_event_live(ops_alerts,revision)))
            """,new{alert})) return;
        await db.Exec("""
            update notify_queue set state='已取消',message='工单状态已变更',updated=clock_timestamp()
            where alert=@alert and state in ('待发送','待重试')
            """,new{alert});
        var rule=await db.One("""
            select r.spec,r.routes,r.revision policy,a.severity,a.state,a.title,a.active,e.action,a.code,
              (select site from group_identity) factory,to_char(e.created at time zone 'Asia/Shanghai','YYYY-MM-DD HH24:MI') localtime
            from ops_alerts a join ops_alert_events e on e.alert=a.id and e.revision=a.revision
              join notify_current r on r.rehearsal=a.rehearsal and r.severity=a.severity
            where a.id=@alert and r.enabled
            """,new{alert});
        if(rule==null)return;
        var spec=rule["spec"]!.Deserialize<NoticeSpec>(Wire)!;
        var routes=rule["routes"]!.Deserialize<Dictionary<string,NoticeRoute>>(Wire)!;
        for(int stage=0;stage<spec.Levels.Length;stage++)
        {
            if(stage>0 && (!rule.Flag("active") || rule.Str("state")=="已关闭"))break;
            var level=spec.Levels[stage];
            var text=spec.Template.Replace("{工厂}",rule.Str("factory")).Replace("{级别}",rule.Str("severity"))
                .Replace("{标题}",rule.Str("title")).Replace("{单号}","#"+alert).Replace("{状态}",rule.Str("state"))
                .Replace("{动作}",rule.Str("action")).Replace("{阶段}",NotifyPolicy.Stage(stage))
                .Replace("{时间}",rule.Str("localtime"));
            var when=await db.Get("""
                select due,due>=shift_at(production_date(due),true) night from
                 (select created+make_interval(mins=>@minutes) due from ops_alert_events
                 where alert=@alert order by revision desc limit 1) t
                """,new{alert,level.Minutes});
            var night=when.Flag("night");
            var group=night?level.Night:level.Day;
            // Dedicated rollout inbox targets must not be duplicated or pre-empted by a duty group.
            var dedicated=rule.Str("code").StartsWith("rollout-",StringComparison.Ordinal);
            var batch=group.Select(k=>routes[k]).Where(r=>!dedicated || r.Channel!="站内信").ToArray();
            if(batch.Length==0)continue;
            await db.Exec("""
                insert into notify_queue(id,rehearsal,severity,policy,alert,event,stage,shift,target,channel,stamp,body,due,next_at)
                select gen_random_uuid(),a.rehearsal,a.severity,@policy,a.id,a.revision,@stage,@shift,t.key,t.channel,t.stamp,
                    @text,@due::timestamptz,@due::timestamptz from ops_alerts a
                    cross join jsonb_to_recordset(@batch::jsonb) t(key text,channel text,stamp text)
                where a.id=@alert
                """,new{alert,stage,policy=rule.Int("policy"),shift=night?"夜班":"白班",text,
                    due=when.Str("due"),batch=JsonSerializer.Serialize(batch,Wire)});
        }
    }

    public async Task<object> Retry(Staff user,RetryNotice input,CancellationToken ct)
    {
        if(user.Role!="admin")throw AccessProfile.Denied();
        if(input.Job<1 || input.Id==Guid.Empty || input.Attempts<1)throw new Rule("请核对发送记录和操作号");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn);
        await Lock(db);
        var args=new{input.Id,input.Job,input.Attempts,user.Login,demo};
        var prior=await db.One("""
            select h.job=@job and h.actor=@login and h.attempt=@attempts and q.rehearsal=@demo same
            from notify_history h join notify_queue q on q.seq=h.job where h.operation=@id
            """,args);
        if(prior!=null)
        {
            if(!prior.Flag("same"))throw new Rule("操作号已使用",409);
            return new{queued=true};
        }
        if(await db.Exec("""
            update notify_queue q set state='待发送',next_at=clock_timestamp(),updated=clock_timestamp(),message='管理员重发'
            from ops_alerts a,notify_current r where q.seq=@job and q.rehearsal=@demo and q.attempts=@attempts
            and q.state='已失败' and a.id=q.alert and notice_event_live(a,q.event) and r.rehearsal=q.rehearsal
            and r.severity=q.severity and r.revision=q.policy and r.enabled
            """,args)!=1)throw new Rule("仅可重发当前工单及策略版本的失败记录",409);
        await db.Exec("""
            insert into notify_history(job,operation,actor,state,attempt,message)
            values(@job,@id,@login,'待发送',@attempts,'管理员确认重发')
            """,args);
        await tx.CommitAsync(ct);
        return new{queued=true};
    }
}
