namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

sealed class Governance(NpgsqlDataSource source,bool demo)
{
    public static Task Actor(Db db,Staff user)=>db.Exec(
        "select set_config('mes.audit_actor',@login,true)",new{user.Login});

    public async Task Record(string login,string route,int status,bool onsite,string trace)
    {
        await using var conn=await source.OpenConnectionAsync();
        await new Db(conn).Exec("""
            insert into audit_trail(actor,kind,subject,status,onsite,trace)
            values(@login,case when @status=403 then '拒绝' else '接口' end,@route,@status,@onsite,@trace)
            """,new{login,route,status,onsite,trace});
    }

    async Task Admin(Db db,Staff staff,bool write)
    {
        if(staff.Role!="admin" || !await staff.Valid(db,demo,write))throw AccessProfile.Denied();
        if(write)await Actor(db,staff);
    }

    const string Alerts="""
        with recent as (
          select actor,kind,max(id) event_id,count(*) hits,max(at) latest from audit_trail
          where at>=now()-interval '15 minutes' and
           ((kind='登录' and status=401) or kind in ('拒绝','导出'))
          group by actor,kind having count(*)>=(select threshold from audit_policy)
        )
        """;

    public async Task<object> Read(Staff staff,string kind,string q,long before,Guid? archive,CancellationToken ct)
    {
        if(kind is not ("" or "登录" or "拒绝" or "接口" or "变更" or "导出" or "处置") || q.Length>80 || before<0)
            throw new Rule("请检查审计类型、关键字和游标");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn);
        await Admin(db,staff,false);
        var result=await db.Get(Alerts+"""
            select (select to_jsonb(p)-'id' from audit_policy p) policy,
              (select count(*) from identity_active_sessions) sessions,
              (select count(*) from audit_trail where at>=current_date) today,
              (select count(*) from audit_trail where at>=current_date and kind='导出') exports,
              (select count(*) from export_permits where state='待审批' and requested>now()-interval '24 hours') waiting,
              coalesce((select json_agg(r) from (
                select * from recent x where not exists(select from audit_reviews a where a.event_id=x.event_id)
                order by latest desc limit 50
              ) r),'[]') alerts,
              coalesce((select json_agg(r) from (
                select id,actor,subject,requested,reviewed,reviewer,reason,actor=@login self,
                  case when (state='待审批' and requested<=now()-interval '24 hours') or
                    (state='已批准' and reviewed<=now()-interval '15 minutes') then '已过期' else state end as state
                from export_permits order by (state='待审批' and requested>now()-interval '24 hours') desc,
                  requested desc limit 100
              ) r),'[]') permits,
              coalesce((select json_agg(r) from (
                select id,at,actor,total,digest from audit_archives order by at desc limit 50
              ) r),'[]') archives,
              coalesce((select json_agg(r order by id desc) from (
                select t.* from audit_trail t
                where (@before=0 or t.id<@before) and (@kind='' or t.kind=@kind)
                and (@archive::uuid is null or exists(select from audit_members m where m.event_id=t.id and m.archive=@archive))
                and (@q='' or strpos(lower(concat_ws(' ',actor,subject,target,trace)),lower(@q))>0)
                order by t.id desc limit 31
              ) r),'[]') items
            """,new{kind,q=q.Trim(),before,archive,staff.Login});
        return result;
    }

    public async Task<object> Change(Staff staff,AuditDecision command,CancellationToken ct)
    {
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn);
        await Admin(db,staff,true);
        var reason=GovernancePolicy.Reason(command.Note);
        var args=new{command.Id,command.EventId,command.Revision,command.Approval,command.Threshold,
            command.Retention,staff.Login,reason,decision=command.Op=="approve"?"已批准":"已驳回"};
        string detail;
        switch(command.Op)
        {
            case "policy":
                GovernancePolicy.Check(command.Threshold,command.Retention);
                if(command.Approval==null)throw new Rule("请选择导出策略");
                var policy=await db.Get("select * from audit_policy where revision=@revision for update",args);
                if(command.Approval==false && policy.Flag("approval"))
                {
                    if(command.Threshold!=policy.Int("threshold") || command.Retention!=policy.Int("retention"))
                        throw new Rule("停用导出审批须单独申请，请先保存其他策略");
                    await db.Exec("""
                        update export_permits set state='已过期' where state='待审批'
                          and fingerprint='disable:'||@revision and requested<=now()-interval '24 hours'
                        """,args);
                    if(await db.Exists("select 1 from export_permits where state='待审批' and fingerprint='disable:'||@revision",args))
                        throw new Rule("停用申请已提交，等待另一位管理员复核",409);
                    await db.Exec("""
                        insert into export_permits(actor,actor_version,subject,fingerprint)
                        values(@login,@version,'停用全厂导出审批 · 策略版本 '||@revision,'disable:'||@revision)
                        """,new{staff.Login,staff.Version,command.Revision});
                    detail="已申请停用导出审批，等待另一位管理员复核";
                    break;
                }
                Check(await db.Exec("""
                  update audit_policy set approval=@approval,threshold=@threshold,retention=@retention,
                    revision=revision+1 where id=1 and revision=@revision
                  """,args));
                detail="更新安全策略";
                break;
            case "approve":
            case "reject":
                if(await db.Exists("select 1 from export_permits where id=@id and actor=@login",args))
                    throw new Rule("申请人不能自行审批",403);
                Check(await db.Exec("""
                    update export_permits set state=@decision,reviewer=@login,reviewed=now(),reason=audit_mask(@reason)
                    where id=@id and state='待审批' and requested>now()-interval '24 hours' and actor<>@login
                    """,args));
                var key=await db.Scalar("select fingerprint from export_permits where id=@id",args);
                if(key.StartsWith("disable:",StringComparison.Ordinal))
                {
                    if(command.Op=="approve")
                        Check(await db.Exec("""
                          update audit_policy set approval=false,revision=revision+1
                          where approval and 'disable:'||revision=@key
                          """,new{key}));
                    detail="停用导出审批"+args.decision;
                }
                else detail="导出"+args.decision;
                break;
            case "ack":
                Check(await db.Exec(Alerts+"""
                    insert into audit_reviews(event_id,reviewer,note)
                    select event_id,@login,audit_mask(@reason) from recent where event_id=@eventid
                    on conflict do nothing
                    """,args));
                detail="确认异常";
                break;
            case "archive":
                await db.Exec("select pg_advisory_xact_lock(hashtextextended(current_schema()||'.archive',0))");
                var sealedId=await db.Scalar("""
                    with page as materialized (
                      select t.id,audit_record(t) document from audit_trail t
                      where not exists(select from audit_members m where m.event_id=t.id)
                      order by t.id limit 1000
                    ), batch as (
                      select count(*) total,jsonb_agg(document order by id) records from page
                    ), sealed as (
                      insert into audit_archives(actor,total,records,digest)
                      select @login,total,records,audit_hash(records) from batch where total>0 returning id
                    ), links as (
                      insert into audit_members select page.id,sealed.id from page cross join sealed
                    ) select id::text from sealed
                    """,args);
                if(sealedId=="")throw new Rule("没有待归档记录");
                detail="封存 "+sealedId;
                break;
            case "verify":
                var verified=await db.Exists("""
                    select 1 from audit_archives a where id=@id and a.digest=audit_hash(a.records)
                    and a.total=jsonb_array_length(a.records) and a.records=(
                        select jsonb_agg(audit_record(t) order by t.id) from audit_members m
                        join audit_trail t on t.id=m.event_id where m.archive=a.id)
                    """,args);
                detail=verified?"封存校验一致":"封存校验失败或不存在";
                break;
            case "cleanup":
                var n=await db.Exec("""
                    delete from access_sessions where id in (
                      select id from access_sessions
                      where least(ended,expires)<now()-make_interval(days=>(select retention from audit_policy))
                      order by expires limit 1000 for update skip locked)
                    """);
                detail=$"清理失效会话 {n} 条";
                break;
            default:throw new Rule("未知审计操作");
        }
        await db.Exec("""
            insert into audit_trail(actor,kind,subject,target,reason)
            values(@login,'处置',@detail,@target,audit_mask(@reason))
            """,new{staff.Login,detail,target=command.Id?.ToString()??command.EventId?.ToString()??"",reason});
        await tx.CommitAsync(ct);
        return new {detail};
    }

    static void Check(int count)
    {
        if(count!=1)throw new Rule("记录已处理、已过期或版本过旧，请刷新",409);
    }
}
