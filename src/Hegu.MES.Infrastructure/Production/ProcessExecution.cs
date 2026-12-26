namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed partial class ProcessDesk
{
    public async Task<object> Design(Staff staff,RouteRequest r,CancellationToken ct)
    {
        ProcessDesign.Check(r.Id,r.Factory,r.Note,r.Revision);
        var submit=r.Action=="提交";
        if(r.Line<1 || !ProcessRoute.Text(r.Product,100) || r.Action is not ("提交" or "发布" or "退回" or "撤销")
            || !submit && r.Retire || (!submit || r.Retire) && (r.Steps!=null || r.Name!=""))
            throw new Rule("请核对路线、操作及提交内容");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn,ct);
        var scope=await Access(db,staff,true);
        if(!(submit || r.Action=="撤销"?scope.Edit:scope.Publish))throw AccessProfile.Denied();
        scope.Check(r.Line);
        var signature=Digest(staff,r);
        if(await Replay(db,r.Id,signature,r.Factory) is {} prior)return prior;
        var key=new {r.Line,r.Product};
        await db.Exec("select pg_advisory_xact_lock(780001,@line)",key);
        var info=await db.Get("""
            select l.config->>'stations' stations,sop_recipe(p.bom,p.rules) recipe
            from lines l,products p where l.id=@line and p.code=@product for share of l,p
            """,key);
        var last=await db.One("""
            select * from process_versions where line=@line and product=@product order by revision desc limit 1
            """,key);
        if((last?.Int("revision")??0)!=r.Revision || submit==(last?.Str("action")=="提交"))
            throw new Rule("版本已变更或审批状态不匹配，请刷新",409);
        var revision=r.Revision+1;
        var version=(last?.Int("version")??0)+(submit?1:0);
        var retire=r.Retire;
        string route,recipe;
        if(submit && !retire)
        {
            route=JsonSerializer.Serialize(ProcessDesign.Build(r,LinePolicy.Devices(info.Str("stations"))),JsonSerializerOptions.Web);
            recipe=info["recipe"]!.ToJsonString();
        }
        else
        {
            var original=submit?await db.Get("""
                select * from process_versions where line=@line and product=@product and action='发布'
                order by revision desc limit 1
                """,key):last!;
            if(submit && original.Flag("retire"))throw new Rule("路线已经停用",409);
            if(!submit && (staff.Login==original.Str("actor"))!=(r.Action=="撤销"))
                throw new Rule("仅提交人可撤销，审批须另一人执行",403);
            retire=submit || original.Flag("retire");
            route=original["route"]!.ToJsonString();
            recipe=original["recipe"]!.ToJsonString();
            if(r.Action=="发布" && !retire)
            {
                if(!JsonNode.DeepEquals(original["recipe"],info["recipe"]))throw new Rule("配方变化，请退回重新编制",409);
                original["route"]!.Deserialize<ProcessRoute>(JsonSerializerOptions.Web)!.Validate(LinePolicy.Devices(info.Str("stations")));
            }
        }
        scope.Check(r.Line);
        await db.Exec("""
            insert into process_versions(operation,line,product,revision,version,action,retire,route,recipe,actor,note,signature)
            values(@id,@line,@product,@revision,@version,@action,@retire,@route::jsonb,@recipe::jsonb,@login,@note,@signature)
            """,new {r.Id,r.Line,r.Product,revision,version,r.Action,retire,route,recipe,staff.Login,r.Note,signature});
        await tx.CommitAsync(ct);
        return new {revision,state=r.Action};
    }

    public async Task<object> Execute(Staff staff,TerminalIdentity client,ProcessRequest r,CancellationToken ct)
    {
        ProcessDesign.Check(r.Id,r.Factory,r.Note,r.Revision);
        var review=r.Action is "复核" or "退回";
        if(!ProcessRoute.Text(r.Batch,100) || r.Action!="记录" && r.Values!=null || !review && !ProcessRoute.Text(r.Device,32))
            throw new Rule("请核对批次、设备和工序参数");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn,ct);
        var scope=await Access(db,staff,true);
        if(!(review?scope.Review:scope.Run))throw AccessProfile.Denied();
        var batch=await db.Get("""
            select o.line,b.wo,b.state,b.qty,b.config->>'stations' stations
            from batches b join orders o on b.wo=o.code where b.code=@batch for no key update of b
            """,new {r.Batch});
        var line=batch.Int("line");
        scope.Check(line);
        var signature=Digest(staff,r);
        if(await Replay(db,r.Id,signature,r.Factory) is {} prior)return prior;
        var row=await db.Get("select * from process_current where batch=@batch",new {r.Batch});
        if(batch.Str("state")!="生产中" || row.Num("revision")!=r.Revision)throw new Rule("工序已更新，请刷新",409);
        var production=new ProductionRepository(db);
        var route=row["route"]!.Deserialize<ProcessRoute>(JsonSerializerOptions.Web)!;
        var progress=new ProcessProgress(row.Int("position"),row.Str("state"));
        var step=progress.Position;
        var stage=route.Steps[step-1];
        var device=review?"现场复核":r.Device;
        if(!review)
        {
            if(!LinePolicy.Devices(batch.Str("stations")).Contains(device) || stage.Device!="" && stage.Device!=device)
                throw new Rule("请使用本工序指定的产线设备",403);
            await Terminals.Check(db,staff,client,"feed",new JsonObject {
                ["batch"]=r.Batch,["device"]=device,["terminal"]=r.Terminal});
        }
        if(r.Action is "开始" or "完成")
        {
            await production.RequireRunningLine(batch.Str("wo"));
            await new QualityManagement(db).Gate("feed",r.Batch,"","");
            await new Quality(db,r.Batch).CheckStep("feed");
            await BulkGate.Step(db,r.Batch,r.Action,route.Steps.Take(step).Any(s=>s.Name=="灌装"),
                r.Action=="完成" && step==route.Steps.Length);
            await IndustryGate.Step(db,r.Batch,stage,r.Action,!route.Steps.Skip(step).Any(s=>s.Feed),
                route.Steps.Take(step).Any(s=>s.Name=="灌装"));
        }
        var readings=r.Action=="记录"?ProcessRoute.Evaluate(stage,r.Values):Array.Empty<ProcessReading>();
        var independent=!review || !await db.Exists("""
            select 1 from process_records where batch=@batch and step=@step and action='记录' and actor=@login
            """,new{r.Batch,step,staff.Login});
        var outstanding=r.Action=="完成" && await new StockRepository(db).OutstandingGrant(r.Batch);
        var elapsed=r.Action!="完成" || await db.Exists("""
            select 1 from process_records where batch=@batch and step=@step and action='开始'
              and created+@seconds*interval '1 second'<=clock_timestamp()
            """,new{r.Batch,step,seconds=stage.MinimumSeconds});
        var next=progress.Next(r.Action,readings.All(x=>x.Passed),independent,outstanding,elapsed,route.Steps.Length);
        if(r.Action=="完成")
        {
            var remaining=route.Steps.Skip(step);
            if(stage.Feed && !remaining.Any(s=>s.Feed) && await production.MissingIngredient(r.Batch)
                && !await db.Exists("select 1 from industry_current where batch=@batch and industry='cosmetics' and not bulk_missing_raw(@batch)",new{r.Batch}))
                throw new Rule("离开最后投料工序前请补齐必需物料",409);
            if(stage.Report && !remaining.Any(s=>s.Report) && (batch.Num("qty")<=0 || await production.AwaitingConfirmation(r.Batch)))
                throw new Rule("离开最后报工工序前请完成报工及确认",409);
        }
        scope.Check(line);
        var revision=r.Revision+1;
        await db.Exec("""
            insert into process_records(operation,batch,revision,step,position,action,state,readings,actor,device,note,signature)
            values(@id,@batch,@revision,@step,@position,@action,@state,@readings::jsonb,@login,@device,@note,@signature)
            """,new {r.Id,r.Batch,revision,step,next.Position,r.Action,next.State,
                readings=JsonSerializer.Serialize(readings,JsonSerializerOptions.Web),staff.Login,device,r.Note,signature});
        await tx.CommitAsync(ct);
        return new {revision,state=next.State};
    }
}
