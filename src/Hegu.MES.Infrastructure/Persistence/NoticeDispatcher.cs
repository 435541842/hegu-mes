namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

sealed class NoticeDispatcher(NpgsqlDataSource source,NoticeChannels channels,bool demo,ILogger<NoticeDispatcher> log)
    : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stop)
    {
        if(channels.Invalid)log.LogError("通知目标配置无效，外发已禁用，请核对工厂及渠道设置");
        return Task.WhenAll(Loop(stop),Loop(stop));
    }

    async Task<JsonObject?> Claim(CancellationToken ct)
    {
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn);
        var row=await db.One("""
            select q.*, notice_event_live(a,q.event) and r.revision=q.policy and r.enabled valid,
              case when @demo and q.target='@admin' then q.stamp='demo'
                else exists(select 1 from users u where '@'||u.login=q.target and u.enabled
                  and u.role_key='admin' and u.revision::text=q.stamp) end authorized
            from notify_queue q join ops_alerts a on a.id=q.alert
            join notify_current r on r.severity=q.severity and r.rehearsal=q.rehearsal
            where q.rehearsal=@demo and q.state in ('待发送','发送中','待重试') and q.next_at<=clock_timestamp()
            order by q.next_at,q.seq limit 1 for update of q skip locked
            """,new{demo});
        if(row==null)return null;
        var seq=(long)row.Num("seq");
        var attempt=(int)row.Num("attempts");
        var inbox=row.Str("channel")=="站内信";
        var expired=row.Str("state")=="发送中";
        if(!row.Flag("valid") || inbox && !row.Flag("authorized") || expired && attempt>=3)
        {
            var state=expired && attempt>=3?"已失败":"已取消";
            var msg=state=="已失败"?"租约超时，请核对接收端后再决定是否重发":"工单、策略或接收账号已变更";
            await db.Exec("""
                update notify_queue set state=@state,message=@msg,lease=null,updated=clock_timestamp() where seq=@seq;
                insert into notify_history(job,actor,state,attempt,message) values(@seq,'系统',@state,@attempt,@msg)
                """,new{seq,state,attempt,msg});
            await tx.CommitAsync(ct);
            return new();
        }
        if(expired)
            await db.Exec("""
                insert into notify_history(job,actor,state,attempt,message) values(@seq,'系统','租约超时',@attempt,'上次投递结果未知')
                """,new{seq,attempt});
        var lease=Guid.NewGuid();
        await db.Exec("""
            update notify_queue set state='发送中',lease=@lease,attempts=attempts+1,
                next_at=clock_timestamp()+interval '60 seconds',updated=clock_timestamp(),message='' where seq=@seq
            """,new{seq,lease});
        row["lease"]=lease.ToString();
        row["attempts"]=attempt+1;
        if(inbox) await Finish(db,row,"");
        await tx.CommitAsync(ct);
        return inbox?new JsonObject():row;
    }

    static async Task Finish(Db db,JsonObject row,string result)
    {
        var attempt=row.Int("attempts");
        var success=result=="";
        int seconds=success?0:NotifyPolicy.RetrySeconds(attempt);
        var state=success?"已受理":seconds==0?"已失败":"待重试";
        var message=success?(row.Str("channel")=="站内信"?"已写入站内消息":"渠道已受理"):result;
        await db.Exec("""
            with done as (
              update notify_queue q set updated=clock_timestamp(),lease=null,
                state=case when @state='待重试' and not exists(
                  select 1 from ops_alerts a,notify_current r where a.id=q.alert and notice_event_live(a,q.event)
                  and r.rehearsal=q.rehearsal and r.severity=q.severity and r.revision=q.policy and r.enabled)
                  then '已取消' else @state end,
                message=@message,next_at=clock_timestamp()+make_interval(secs=>@seconds)
              where q.seq=@seq and q.state='发送中' and q.lease=@lease returning seq,state
            ) insert into notify_history(job,actor,state,attempt,message)
                select seq,'系统',state,@attempt,@message from done
            """,new{seq=(long)row.Num("seq"),lease=Guid.Parse(row.Str("lease")),attempt,state,message,seconds});
    }

    async Task Loop(CancellationToken stop)
    {
        while(!stop.IsCancellationRequested)
        {
            try
            {
                var row=await Claim(stop);
                if(row==null){await Task.Delay(2000,stop);continue;}
                if(row.Count==0)continue;
                // No database locks or connections are held while contacting a provider.
                var result=await channels.Send(row,stop);
                await using var conn=await source.OpenConnectionAsync(stop);
                await Finish(new Db(conn),row,result);
            }
            catch(Exception e) when(!stop.IsCancellationRequested)
            {
                log.LogWarning("通知调度暂未完成 {Type} {Code}",e.GetType().Name,(e as PostgresException)?.SqlState);
                await Task.Delay(3000,stop);
            }
        }
    }
}
