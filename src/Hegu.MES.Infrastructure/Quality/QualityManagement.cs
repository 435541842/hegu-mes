namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;

sealed class QualityManagement(Db db):IQualityManagement
{
    static readonly JsonSerializerOptions Wire=new(JsonSerializerDefaults.Web);
    public async Task Publish(QualitySpecRequest r,SamplingPlan plan)
    {
        var table=r.Stage=="IQC"?"materials":"products";
        var filter=r.Stage=="IQC"?" and kind<>'半成品'":"";
        if(!await db.Exists($"select 1 from {table} where code=@item{filter} for update",new {r.Item}))
            throw new Rule("请选择已建档的外购物料或产品编码");
        if(await db.Exec("""
          insert into q_specs(stage,item,version,enabled,samples,accept,tests,retention,operation)
          select @stage,@item,@version+1,@enabled,@samples,@accept,@tests::jsonb,@retention,@id
          where @version=coalesce((select max(version) from q_specs where stage=@stage and item=@item),0)
          """,new {r.Stage,r.Item,r.Version,r.Enabled,r.Samples,r.Accept,tests=JsonSerializer.Serialize(plan.Tests,Wire),r.Retention,r.Id})!=1)
            throw new Rule("标准版本已变化，请刷新",409);
    }
    public async Task CheckDirectReceipt(string material,string lot)
    {
        if(await db.Exists("""
            select 1 from q_current where stage='IQC' and item=@material and enabled
             and not exists(select 1 from incoming_lots where lot=@lot)
            """,new {material,lot}))throw new Rule("此物料已启用 IQC，请通过采购单收货或按采购退货单换货");
    }
    public async Task Gate(string action,string batch,string lot,string verdict)
    {
        if(action=="incomingCheck")
        {
            await db.Get("select code from lots where code=@lot for update",new {lot});
            var s=await db.Scalar("select status from q_tasks where stage='IQC' and target=@lot",new {lot});
            if(s!="" && !(s=="合格" || s=="退货" && verdict=="不合格"))
                throw new Rule("请先完成 IQC 抽样，退货处置仅允许判为不合格");
            return;
        }
        var close=action is "close" or "split";
        var release=action is "release" or "releaseWip";
        if(await db.Exists("""
            select 1 from q_tasks where target=@batch and
              ((stage='IPQC' and status<>'合格' and (@strict or status<>'待检'))
              or (stage='FQC' and status<>'合格' and (@release or status<>'待检')))
            """,new {batch,strict=close||release,release}))
            throw new Rule("批次有未完成的 QMS 检验或隔离，请在质量作业中处理");
    }
    // Lock the physical record first, in the same order as original release commands.
    async Task<JsonObject> Lock(string stage,string target,int revision)
    {
        var table=stage=="IQC"?"lots":"batches";
        await db.Get($"select code from {table} where code=@target for update",new {target});
        return await db.Get("select * from q_board where stage=@stage and target=@target and revision=@revision",
            new {stage,target,revision});
    }
    async Task Advance(string stage,string target,string status)=>
        await db.Exec("update q_tasks set status=@status,revision=revision+1 where stage=@stage and target=@target",new {stage,target,status});
    public async Task<(SampleVerdict,string)> Inspect(SamplingRequest r,string issue)
    {
        var task=await Lock(r.Stage,r.Target,r.Revision);
        var status=task.Str("status");
        if(status is not ("待检" or "待复检") && !(status=="合格" && r.Stage=="IPQC"))throw new Rule("任务已处理",409);
        if((r.Stage,task.Str("physical")) is not (("IQC","待检") or ("IPQC","生产中") or ("FQC","已结批" or "待放行")))
            throw new Rule("请核对采购待检、生产中或已结批状态");
        var plan=new SamplingPlan(task.Int("samples"),(int)task.Num("accept"),task["tests"]!.Deserialize<QualityLimit[]>(Wire)!);
        var result=plan.Evaluate(r.Readings);
        await db.Exec("""
           insert into q_results(operation,stage,target,revision,readings,defects,passed)
            values(@id,@stage,@target,@revision,@data::jsonb,@defects,@passed)
           """,new {r.Id,r.Stage,r.Target,r.Revision,data=JsonSerializer.Serialize(r.Readings),result.Defects,result.Passed});
        if(status=="待复检")
            await db.Exec("""
             update q_cases c set retest=@id from q_results o where o.operation=c.observation
              and o.stage=@stage and o.target=@target and c.execution is not null and c.retest is null and c.plan='返工'
             """,new {r.Id,r.Stage,r.Target});
        if(!result.Passed)
            await db.Exec("insert into q_cases(issue,observation) values(@issue,@id)",new {issue,r.Id});
        if(!result.Passed && r.Stage=="IPQC")
            await db.Exec("""
                update grants g set blocked=true from allocations a where a.id=g.allocation and a.batch=@target and g.active
                """,new {r.Target});
        await Advance(r.Stage,r.Target,!result.Passed?"隔离":status=="待复检"?"待验证":"合格");
        return (result,issue);
    }

    public async Task Resolve(ResolutionRequest r,string action,string actor,DateOnly? due)
    {
        var task=await Lock(r.Stage,r.Target,r.Revision);
        var args=new {r.Issue,r.Id,r.Stage,r.Target};
        var c=await db.Get("""
          select c.*,p.actor author,x.actor executor from q_cases c join q_results o on c.observation=o.operation
          left join events p on c.proposal=p.id left join events x on c.execution=x.id
          where c.issue=@issue and o.stage=@stage and o.target=@target and c.verification is null
          """,args);
        var status=task.Str("status");
        string next;
        switch(action)
        {
            case "qPlan" when status=="隔离" && c["execution"]==null:
                await db.Exec("""
                  update q_cases set plan=@plan,cause=@cause,prevention=@prevention,owner_name=@owner,due=@due,
                   proposal=@id,approval=null where issue=@issue
                  """,new {r.Issue,r.Plan,r.Cause,r.Prevention,r.Owner,due,r.Id});
                next="待审批";break;
            case "qApprove" when status=="待审批" && c["proposal"]!=null && c["execution"]==null:
                if(c.Str("author")==actor)throw new Rule("申请人与审批人必须不同",403);
                await db.Exec("update q_cases set approval=@id where issue=@issue",args);
                next=r.Decision=="通过"?"待执行":"隔离";break;
            case "qExecute" when status=="待执行" && c["approval"]!=null && c["execution"]==null:
                await db.Exec("update q_cases set execution=@id,cost=@cost where issue=@issue",new {r.Issue,r.Id,r.Cost});
                next=c.Str("plan")=="返工"?"待复检":c.Str("plan");break;
            case "qVerify" when c["execution"]!=null && (c.Str("plan")!="返工" || c["retest"]!=null):
                if(c.Str("executor")==actor)throw new Rule("执行人与效果验证人必须不同",403);
                await db.Exec("update q_cases set verification=@id where issue=@issue",args);
                var pending=await db.Exists("""
                    select 1 from q_cases c join q_results o on c.observation=o.operation
                     where o.stage=@stage and o.target=@target and c.verification is null
                    """,args);
                next=status=="待验证" && !pending?"合格":status;break;
            default:throw new Rule("当前状态不允许此处置",409);
        }
        await Advance(r.Stage,r.Target,next);
    }
    public async Task DisposeSample(SampleDisposalRequest r)
    {
        if(await db.Exec("""
          update q_samples set disposal=@id where target=@target and disposal is null
            and due<=(now() at time zone 'Asia/Shanghai')::date
          """,new {r.Target,r.Id})!=1)throw new Rule("留样未到期或已处置",409);
    }
}
