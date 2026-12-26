namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;

sealed partial class ProcessDesk
{
    public async Task<object> Activate(Staff staff,IndustryActivation r,CancellationToken ct)
    {
        ProcessDesign.Check(r.Id,r.Factory,r.Note,r.Revision);
        var submit=r.Action=="提交";
        if(r.Line<1 || !ProcessRoute.Text(r.Product,64) || r.Action is not ("提交" or "发布" or "退回" or "撤销")
            || !submit && r.Industry!="")throw new Rule("请核对产线、产品和操作");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn,ct);
        var scope=await Access(db,staff,true);
        if(!(submit || r.Action=="撤销"?scope.Edit:scope.Publish))throw AccessProfile.Denied();
        scope.Check(r.Line);
        var signature=Digest(staff,new {demo,activation=r});
        if(await Replay(db,r.Id,signature,r.Factory) is {} prior)return prior;
        var key=new {demo,r.Line,r.Product};
        await db.Exec("select pg_advisory_xact_lock(780001,@line)",key);
        if(!await db.Exists("select 1 from lines,products where lines.id=@line and products.code=@product",key))
            throw new Rule("产线或产品不存在");
        var last=await db.One("""
            select * from industry_versions where rehearsal=@demo and line=@line and product=@product
            order by revision desc limit 1
            """,key);
        if((last?.Int("revision")??0)!=r.Revision || submit==(last?.Str("action")=="提交"))
            throw new Rule("行业方案已变化或审批状态不相符，请刷新",409);
        if(!submit && (staff.Login==last!.Str("actor"))!=(r.Action=="撤销"))
            throw new Rule("审批须另一人执行，仅提交人可撤销",403);
        var industry=submit?r.Industry:last!.Str("industry");
        var plan=submit?await IndustryGate.Plan(db,demo,r.Line,r.Product,industry):last!["plan"]!.AsObject();
        if(r.Action=="发布" && !JsonNode.DeepEquals(plan,await IndustryGate.Plan(db,demo,r.Line,r.Product,industry)))
            throw new Rule("方案依赖已变化，请退回重提",409);
        var revision=r.Revision+1;
        scope.Check(r.Line);
        await db.Exec("""
            insert into industry_versions(operation,rehearsal,line,product,revision,action,industry,plan,actor,note,signature)
            values(@id,@demo,@line,@product,@revision,@action,@industry,@plan::jsonb,@login,@note,@signature)
            """,new {r.Id,demo,r.Line,r.Product,revision,r.Action,industry,plan=plan.ToJsonString(),staff.Login,r.Note,signature});
        await tx.CommitAsync(ct);
        return new {revision,state=r.Action};
    }

    public async Task<object> Clear(Staff staff,TerminalIdentity client,ClearanceRequest r,CancellationToken ct)
    {
        ProcessDesign.Check(r.Id,r.Factory,r.Note,r.Revision);
        var clean=r.Action=="清场";
        if(!ProcessRoute.Text(r.Batch,100) || !ProcessRoute.Text(r.Device,32) || string.IsNullOrEmpty(r.Photo) ||
           (clean?!ProcessRoute.Text(r.Vessel,60):r.Action!="首件" || r.Vessel!="" || r.Units!=0))
            throw new Rule("请核对批号、设备、照片、容器及动作");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn,ct);
        var scope=await Access(db,staff,true);
        if(!scope.Run)throw AccessProfile.Denied();
        var key=new {demo,r.Batch};
        var b=await db.Get("""
            select b.wo,b.state,b.config->>'stations' stations,o.line from batches b join orders o on b.wo=o.code
            where b.code=@batch for no key update of b
            """,key);
        var line=b.Int("line");
        scope.Check(line);
        var signature=Digest(staff,new {demo,clearance=r});
        if(await Replay(db,r.Id,signature,r.Factory) is {} prior)return prior;
        var row=await db.Get("""
            select i.*,p.revision step_revision,p.state,p.stage from industry_current i join process_current p using(batch)
            where i.batch=@batch and i.rehearsal=@demo
            """,key);
        var step=row["stage"]!.Deserialize<ProcessStep>(JsonSerializerOptions.Web)!;
        if(b.Str("state")!="生产中" || row.Num("step_revision")!=r.Revision ||
            (clean?r.Revision!=0 || row["vessel"]!=null:step.Name!="灌装" || row.Str("state") is not ("合格" or "已复核") || row.Flag("first_ok")))
            throw new Rule("清场须在首道工序前，首件须在灌装参数合格后，且不可重复",409);
        if(!LinePolicy.Devices(b.Str("stations")).Contains(r.Device) || step.Device!="" && step.Device!=r.Device)
            throw new Rule("请使用本工序指定设备",403);
        await Terminals.Check(db,staff,client,"feed",new JsonObject {["batch"]=r.Batch,["device"]=r.Device,["terminal"]=r.Terminal});
        await new ProductionRepository(db).RequireRunningLine(b.Str("wo"));
        await new QualityManagement(db).Gate("feed",r.Batch,"","");
        var photo=InspectionPhoto.Parse(r.Photo);
        var evidence=await InspectionPhoto.Verify(photo);
        evidence["device"]=r.Device;
        evidence["revision"]=r.Revision;
        var vessel=r.Vessel.ToUpperInvariant();
        string? targets=null;
        if(clean)
        {
            var parts=row["plan"]!["parts"]!.Deserialize<FormulaPart[]>(JsonSerializerOptions.Web)!;
            var doses=IndustryProduction.Scale(parts,r.Units);
            targets=JsonSerializer.Serialize(new {r.Units,doses,kg=doses.Sum(x=>x.MassKg)},JsonSerializerOptions.Web);
            await db.Exec("select pg_advisory_xact_lock(hashtextextended(@vessel,8000))",new {vessel});
            if(await db.Exists("""
                  select 1 from industry_logs c join batches b on c.batch=b.code
                  where c.vessel=@vessel and b.state='生产中'
                  """,new {vessel}))throw new Rule("容器已有在产料体",409);
        }
        else IndustryGate.Progress(row).RequireBulk();
        scope.Check(line);
        await db.Exec("""
            insert into industry_logs(operation,batch,action,vessel,targets,photo,evidence,actor,note,signature)
            values(@id,@batch,@action,nullif(@vessel,''),@targets::jsonb,@photo,@evidence::jsonb,@login,@note,@signature)
            """,new {r.Id,r.Batch,r.Action,vessel,targets,photo,evidence=evidence.ToJsonString(),staff.Login,r.Note,signature});
        await tx.CommitAsync(ct);
        return new {revision=r.Revision,state=r.Action};
    }
}
