namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;

static partial class Workflow
{
    static async Task<object> Act(Db db,NpgsqlConnection conn,Staff user,bool demo,WorkflowRequest input,string note,string id,string digest)
    {
        var ticket=input.Ticket??"";
        var actor=user.Login;
        var admin=user.Role=="admin";
        var header=await db.Get("select reference,kind from wf_cases where ticket=@ticket",new{ticket});
        var kind=header.Str("kind");
        var reference=header.Str("reference");
        // All PO paths lock the source document before the case, including legacy cancellation.
        if(reference!="")await db.Get("select code from purchase_orders where code=@reference for update",new{reference});
        var row=await db.Get("select * from wf_cases where ticket=@ticket for update",new{ticket});
        if(row.Str("status")!="待审批" || row.Int("revision")!=input.Revision)
            throw new Rule("流程已变化，请刷新后核对",409);
        var route=row["route"]!.Deserialize<ApprovalBranch>(Wire)!;
        int step=(int)row.Num("step");
        var node=route.Steps[step];
        var requester=row.Str("requester");
        var status="待审批";
        var decision="";
        var owner="";
        var target="";
        var next=step;
        var people=await PeopleList(db,demo);
        bool Can(string login)=>people.Any(x=>x.Login==login && Eligible(x,kind));
        if(input.Action=="remind"){
            if(!admin && actor!=requester)throw AccessProfile.Denied();
            if(await db.Exists("select 1 from wf_history where ticket=@ticket and step=@step and decision='人工催办' and created>now()-interval '1 minute'",new{ticket,step}))
                throw new Rule("该节点一分钟内已催办",409);
            decision="人工催办";
        }else if(input.Action=="withdraw"){
            if(actor!=requester)throw AccessProfile.Denied();
            decision="撤销";
            status="已撤销";
        }else{
            var assign=input.Action=="assign";
            if(assign && !admin || !assign && (!Can(actor) || actor==requester))throw AccessProfile.Denied();
            var task=await db.One("""
                select * from wf_tasks where ticket=@ticket and step=@step and not voted
                  and (case when @assign then owner=@slot else assignee=@actor end) for update
                """,new{ticket,step,assign,slot=input.Owner??"",actor})??throw AccessProfile.Denied();
            owner=task.Str("owner");
            if(input.Action is "delegate" or "assign"){
                target=input.Target??"";
                if(!assign && owner!=actor)throw new Rule("受托人不能继续委托",403);
                if(!Can(target) || target==requester || target==task.Str("assignee") || assign && target==actor && owner!=actor)
                    throw new Rule("请指定具备业务权限且与申请人独立的其他审批人");
                if(await db.Exists("select 1 from wf_tasks where ticket=@ticket and owner<>@owner and (assignee=@target or owner=@target)",new{ticket,owner,target}))
                    throw new Rule("受托人已参与该审批路径",409);
                await db.Exec("update wf_tasks set assignee=@target where ticket=@ticket and owner=@owner",new{target,ticket,owner});
                decision=(assign?"管理员改派":"委托")+" · "+task.Str("assignee")+" → "+target;
            }else if(input.Action is "approve" or "reject"){
                await db.Exec("update wf_tasks set voted=true where ticket=@ticket and owner=@owner",new{ticket,owner});
                var remaining=await db.Exists("select 1 from wf_tasks where ticket=@ticket and step=@step and not voted",new{ticket,step});
                var result=ApprovalRoute.Vote(node.Mode,input.Action=="approve",remaining?1:0,step==route.Steps.Length-1);
                if(result=="下一节点")next++;
                if(result is "已驳回" or "已批准")status=result;
                decision=result=="已驳回"?"驳回":"同意 · "+result;
            }else throw new Rule("不支持该流程操作");
        }
        await db.Exec("""
            update wf_cases set status=@status,step=@next,revision=revision+1,changed=clock_timestamp(),
              due=case when step<>@next then clock_timestamp()+@minutes*interval '1 minute' else due end,
              reminded=case when step<>@next then null else reminded end
            where ticket=@ticket
            """,new{ticket,status,next,minutes=route.Steps[next].Minutes});
        await History(db,ticket,id,step,actor,decision,note,owner,target);
        if(status!="待审批" && row["payload"]?["form"]!=null)
            await AutomationStore.Decided(db,ticket,status,actor);
        if(status!="待审批" && kind=="采购"){
            var repo=new Purchasing(db);
            var action=status switch{"已批准"=>"poApprove","已驳回"=>"poReject",_=>"poCancel"};
            var processing = new Application.Modules.Purchasing.PurchaseProcessing(repo);
            var nextOrder = await processing.Decide(reference, action, actor, null, id, note);
            await Record(db,user,id,action,note,digest,new{po=reference,status=nextOrder.Status,revision=nextOrder.Revision,ticket,ok=true,id});
            await repo.Record(id,reference,nextOrder.Revision,nextOrder.Status,"");
        }
        if(status=="已批准" && kind is "付款" or "退款"){
            var p=row["payload"]!.AsObject();
            await new Finance(db,conn).PostChecked(id,reference,(long)p.Num("statement"),(long)p.Num("revision"),kind,
                row.Num("amount"),p.Need("reference"),DateOnly.ParseExact(p.Need("booked"),"yyyy-MM-dd"),null,actor,note,true);
            await Record(db,user,id,"payment",note,digest,new{po=reference,status,ticket,ok=true,id});
        }
        return new{ticket,status,revision=input.Revision+1,step=next};
    }

    static async Task Record(Db db,Staff user,string id,string action,string note,string digest,object response)
    {
        var audit=new AuditRepository(db);
        await audit.Append(id,action,user.Login,user.Name,"workflow","workflow","","","",0,note,"wf-"+digest,null);
        await audit.SaveReceipt(id,Json(response));
    }

    internal static async Task Remind(NpgsqlDataSource pool,CancellationToken stop)
    {
        await using var cmd=pool.CreateCommand("""
            with pending as (
             select ticket from wf_cases where status='待审批' and due<=now() and reminded is null
             order by due limit 100 for update skip locked
            ), mark as (
             update wf_cases f set reminded=clock_timestamp() from pending p where f.ticket=p.ticket
             returning f.ticket,f.step
            )
            insert into wf_history(ticket,operation,step,actor,decision,note,owner,target)
            select ticket,'due-'||ticket||'-'||step,step,'系统','超时催办','该节点已超过办理时限','','' from mark
            """);
        await cmd.ExecuteNonQueryAsync(stop);
    }
}
