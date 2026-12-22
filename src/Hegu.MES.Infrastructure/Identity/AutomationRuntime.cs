namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

sealed partial class AutomationStore
{
    static Task<int> Log(Db db,long run,int step,string actor,string detail)=>db.Exec("""
        insert into auto_logs(run,step,actor,detail) values(@run,@step,@actor,audit_mask(@detail))
        """,new{run,step,actor,detail});

    static async Task<bool> Create(Db db,JsonObject row,string evt,string? number,Staff user,string route,string? ticket)
    {
        var id=await db.Scalar("""
            insert into auto_runs(code,version,event,number,actor,actor_version,matched,route,ticket,state,due)
            values(@code,@version,@evt,@number,@login,@actorVersion,@matched,@route,@ticket,
              case when @ticket::text is null then '待执行' else '待审批' end,
              case when @ticket::text is null then now() end)
            on conflict(code,event) do nothing returning id
            """,new{code=row.Str("code"),version=row.Int("version"),evt,number,user.Login,actorVersion=user.Version,matched=route[0]=='Y',route,ticket});
        if(id=="")return false;
        await Log(db,long.Parse(id),0,user.Login,string.Join(" → ",route.Select(x=>x=='Y'?"主分支":"否则分支"))+(ticket==null?" · 已入队":" · 等待 "+ticket));
        return true;
    }

    // Called inside the form submission transaction, after validation and before committing its serial.
    internal static async Task<string?> Submitted(Db db,Staff staff,FormEntry entry,ExtensionForm form,
        Dictionary<string,string> values,string number,bool demo)
    {
        var row=await db.One("""
            select f.code,f.version,p.spec from auto_flows f join auto_plans p using(code,version)
            where f.enabled and f.form=@code for share of f
            """,new{entry.Code});
        if(row==null)return null;
        var plan=Plan(row);
        if(plan.FormVersion!=entry.Version)throw new Rule("表单版本已变，请联系管理员重新发布自动化流程",409);
        var route=plan.Route(form,values);
        var path=plan.Resolve(route);
        string? ticket=null;
        if(!string.IsNullOrEmpty(path.Approval))
        {
            var amount=AutomationPlan.AmountOf(path,values);
            var fields=form.Fields.Where(f=>path.Show?.Contains(f.Key)==true)
                .Select(f=>new {f.Label,value=values.GetValueOrDefault(f.Key,"")}).ToArray();
            ticket=await Workflow.Start(db,path.Approval,staff.Login,form.Title+" · "+number,amount,"",
                new{note="扩展表单 "+number,number,form=entry.Code,entry.Version,fields},
                expectedVersion:path.Version,demo:demo)??throw new Rule("自动化绑定的审批模板已停用",409);
        }
        if(!await Create(db,row,"单据 "+number,number,staff,route,ticket))throw Stale();
        return ticket;
    }

    // The final vote and release of subsequent actions are one database transaction.
    internal static async Task Decided(Db db,string ticket,string status,string actor)
    {
        var id=await db.Scalar("""
            update auto_runs set state=case when @status='已批准' then '待执行' else @status end,
              due=case when @status='已批准' then now() end,revision=revision+1,changed=now()
            where ticket=@ticket and state='待审批' returning id
            """,new{ticket,status});
        if(id!="")await Log(db,long.Parse(id),0,actor,"审批 · "+status);
    }

    static Staff Publisher(JsonObject row)=>new(row.Str("publisher"),"admin","",row.Str("actor_version"),false);
    static Task<bool> Daily(Db db,JsonObject row,DateTimeOffset when)=>
        Create(db,row,"每日 "+when.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd"),
            null,Publisher(row),"Y",null);

    public async Task<bool> Tick(CancellationToken ct)
    {
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn);
        var timer=await db.One("""
            select f.code,f.version,f.due,p.spec,p.publisher,p.actor_version from auto_flows f join auto_plans p using(code,version)
            where f.enabled and f.due<=now() order by f.due limit 1 for update of f skip locked
            """);
        if(timer!=null)
        {
            var due=timer["due"]!.GetValue<DateTimeOffset>();
            await Daily(db,timer,due);
            await db.Exec("update auto_flows set due=@next where code=@code",new{
                next=AutomationPlan.Next(Plan(timer).Hour,due),code=timer.Str("code")});
            await tx.CommitAsync(ct);
            return true;
        }
        var row=await db.One("""
            select r.*,p.publisher,p.actor_version as publisher_version,p.spec from auto_runs r join auto_plans p using(code,version)
            where r.due<=now() and r.state in ('待执行','等待中','重试中')
            order by r.due,r.id limit 1 for update of r skip locked
            """);
        if(row==null)return false;
        var id=Id(row);
        var index=(int)row.Num("step");
        var flow=Plan(row);
        var steps=flow.Resolve(row["route"]?.GetValue<string>()??(row.Flag("matched")?"Y":"N")).Steps;
        var step=steps[index];
        var owner=new Staff(row.Str("publisher"),"admin","",row.Str("publisher_version"),false);
        await tx.SaveAsync("action",ct);
        try
        {
            if(!await owner.ValidAccount(db,demo,true))throw new Rule("发布账号权限已变化");
            string detail;
            switch(step.Kind)
            {
                case "通知":
                    await db.Exec("""
                        insert into auto_notices(run,step,recipient,actor_version,body,urgent)
                        values(@id,@index,@recipient,@revision,@body,false)
                        """,new{id,index,recipient=row.Str("actor"),revision=row.Str("actor_version"),body=step.Text});
                    detail="已通知发起人";
                    break;
                case "报表":
                    detail="已投递报表 · "+await DeskService.AutomatedReport(db,owner,step);
                    break;
                case "等待":
                    detail=$"等待 {step.Minutes} 分钟";
                    break;
                default:throw new Rule("动作无效");
            }
            var done=index+1==steps.Length;
            int minutes=step.Kind=="等待"?step.Minutes:0;
            await db.Exec("""
                update auto_runs set step=step+1,state=@state,failures=0,changed=clock_timestamp(),revision=revision+1,
                   due=case when not @done then clock_timestamp()+@minutes*interval '1 minute' end
                where id=@id
                """,new{id,minutes,done,state=done?"已完成":minutes>0?"等待中":"待执行"});
            await Log(db,id,index+1,"系统",detail);
        }
        catch(Exception ex) when(!ct.IsCancellationRequested && ex is Rule or PostgresException)
        {
            await tx.RollbackAsync("action",ct);
            var failures=(int)row.Num("failures")+1;
            var terminal=failures>=3;
            var message=ex is Rule rule?rule.Message:"数据库执行异常";
            await db.Exec("""
                update auto_runs set failures=@failures,changed=now(),revision=revision+1,
                  state=case when @terminal then '失败' else '重试中' end,
                  due=case when not @terminal then now()+@delay*interval '1 second' end
                where id=@id
                """,new{id,failures,terminal,delay=failures==1?5:30});
            await Log(db,id,index+1,"系统",$"第 {failures} 次失败 · {message}");
            if(terminal)await db.Exec("""
                insert into auto_notices(run,step,recipient,actor_version,body,urgent)
                values(@id,-1,@login,@version,'流程失败，请在执行日志中核对',true) on conflict do nothing
                """,new{id,owner.Login,owner.Version});
        }
        await tx.CommitAsync(ct);
        return true;
    }
}

