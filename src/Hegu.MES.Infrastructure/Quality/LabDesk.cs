namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;

sealed partial class LabDesk(NpgsqlDataSource source,bool demo)
{
    static readonly JsonSerializerOptions Web=JsonSerializerOptions.Web;
    sealed record Scope(Staff Staff,AccessProfile? Profile)
    {
        public void Require(string permission,int line=0)
        {
            if(Profile==null)Permissions.Authorize(Staff.Role,permission);
            else
            {
                if(line>0 && !Profile.Lines.Contains(line))throw AccessProfile.Denied();
                Profile.Authorize(permission,DateTimeOffset.UtcNow);
            }
        }
        public bool Can(string permission)
        {
            try { Require(permission); return true; }
            catch(Rule) { return false; }
        }
    }

    async Task<Scope> Access(Db db,Staff user,string menu,bool write=false)
    {
        if(!await user.Valid(db,demo,write))throw AccessProfile.Denied();
        var profile=user.Role=="custom"?await ScopedAccess.Load(db,user):null;
        if(!WorkspaceMenu.Visible(menu,user.Role,profile,DateTimeOffset.UtcNow))throw AccessProfile.Denied();
        return new(user,profile);
    }

    static void ValidateKey(string industry,string item,string stage)
    {
        if(!IndustryCatalog.Templates.Any(t=>t.Code==industry) || !LabProtocol.Text(item,64) || !LabProtocol.Stages.Contains(stage))
            throw new Rule("请核对行业、检验对象编码和阶段");
    }

    static async Task Lock(Db db,string key)=>await db.Exec(
        "select pg_advisory_xact_lock(hashtextextended(@key,7900))",new{key});

    static string Digest(Staff user,object input)=>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{user.Login,input})));

    async Task<JsonObject?> Replay(Db db,Guid id,string signature,string factory)
    {
        if(!await db.Exists("select 1 from group_identity where site=@factory",new{factory}))throw AccessProfile.Denied();
        await Lock(db,id.ToString());
        var row=await db.One("""
            select revision,action state,signature,rehearsal from lab_standards where operation=@id
            union all
            select e.revision,case when e.action='处置' then '已处置' else e.progress->>'phase' end,
                   e.signature,s.rehearsal from lab_events e join lab_samples s on s.operation=e.sample where e.operation=@id
            """,new{id});
        if(row==null)return null;
        if(row.Flag("rehearsal")!=demo || row.Str("signature")!=signature)throw new Rule("操作号已被其他请求使用",409);
        row.Remove("signature");
        row.Remove("rehearsal");
        return row;
    }

    public async Task<object> Design(Staff user,LabStandardRequest r,CancellationToken ct)
    {
        LabDesign.Validate(r.Id,r.Factory,r.Revision,r.Note);
        ValidateKey(r.Industry,r.Item,r.Stage);
        var submit=r.Action=="提交";
        if(r.Action is not ("提交" or "发布" or "退回" or "撤销") || !submit && r.Retire ||
            (!submit || r.Retire) && (r.Points!=null || r.KeepDays!=0 || r.Basis!=""))
            throw new Rule("审批或停用不得改写检验内容");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn,ct);
        var scope=await Access(db,user,"qstandards",true);
        scope.Require("labDesign");
        var signature=Digest(user,r);
        if(await Replay(db,r.Id,signature,r.Factory) is {} prior)return prior;
        var key=new {demo,r.Industry,r.Item,r.Stage};
        await Lock(db,JsonSerializer.Serialize(key));
        var last=await db.One("""
            select * from lab_standards where rehearsal=@demo and industry=@industry and item=@item and stage=@stage
            order by revision desc limit 1
            """,key);
        if((last?.Int("revision")??0)!=r.Revision || submit==(last?.Str("action")=="提交"))
            throw new Rule("标准已变化或审批状态不匹配，请刷新",409);
        var revision=r.Revision+1;
        var version=(last?.Int("version")??0)+(submit?1:0);
        var retire=r.Retire;
        string protocol;
        if(submit && !retire)protocol=JsonSerializer.Serialize(LabDesign.Build(r),Web);
        else
        {
            var original=submit?await db.Get("""
                select * from lab_live where rehearsal=@demo and industry=@industry and item=@item and stage=@stage and not retire
                """,key):last!;
            if(!submit && (user.Login==original.Str("actor"))!=(r.Action=="撤销"))
                throw new Rule("审批必须由另一人完成，撤销仅限提交人",403);
            retire=submit || original.Flag("retire");
            protocol=original["protocol"]!.ToJsonString();
        }
        scope.Require("labDesign");
        await db.Exec("""
            insert into lab_standards(operation,rehearsal,industry,item,stage,revision,version,action,retire,protocol,actor,note,signature)
            values(@id,@demo,@industry,@item,@stage,@revision,@version,@action,@retire,@protocol::jsonb,@login,@note,@signature)
            """,new {r.Id,demo,r.Industry,r.Item,r.Stage,revision,version,r.Action,retire,protocol,user.Login,r.Note,signature});
        await tx.CommitAsync(ct);
        return new {revision,state=r.Action};
    }

    public async Task<object> Test(Staff user,LabSampleRequest r,CancellationToken ct)
    {
        var permission=LabDesign.Permission(r);
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn,ct);
        var scope=await Access(db,user,"qms",true);
        await Lock(db,"sample:"+r.Code);
        var key=new {demo,r.Code,user.Login};
        // Serialize both new samples and subsequent tracking results with filling and shipment.
        var bound=r.Batch!="" || await db.Exists("""
            select 1 from lab_samples s join lab_bindings l on l.sample=s.operation
            where s.rehearsal=@demo and s.code=@code
            """,key);
        if(bound)
        {
            await db.Get("""
                select b.code from batches b where b.code=case when @batch<>'' then @batch else
                  (select l.batch from lab_samples s join lab_bindings l on l.sample=s.operation
                    where s.rehearsal=@demo and s.code=@code) end for no key update of b
                """,new {r.Batch,demo,r.Code});
        }
        var current=await db.One("""
            select b.*,exists(select from lab_events where sample=b.operation and actor=@login and reading is not null) measured
            from lab_board b where b.rehearsal=@demo and b.code=@code
            """,key);
        if(current==null && r.Action!="登记")throw new Rule("样品不存在或不在当前范围",409);
        var line=current?.Int("line")??r.Line;
        scope.Require(permission,line);
        var signature=Digest(user,r);
        if(await Replay(db,r.Id,signature,r.Factory) is {} prior)return prior;
        if((current?.Int("revision")??0)!=r.Revision || (current==null)!=(r.Action=="登记"))
            throw new Rule("样品编号重复、样品不存在或记录已更新",409);
        LabProtocol spec;
        LabProgress progress;
        var sample=r.Id;
        DateTimeOffset created;
        LabReading? reading=null;
        if(current==null)
        {
            var standard=await db.Get("""
                select industry,item,stage,protocol from lab_standards where operation=@publication
                and rehearsal=@demo and action='发布' and not retire
                """,new {r.Publication,demo});
            if(bound)
            {
                if(!await db.Exists("""
                     select 1 from bulk_ready where rehearsal=@demo and batch=@batch and line=@line and retest=@retest
                        and lot=@lot and publication=@publication
                     """,new{demo,r.Batch,line,r.Lot,r.Publication,r.Retest}))
                    throw new Rule("批号、产线、标准或取样阶段与生产批次不匹配",409);
            }
            else
            {
                await Lock(db,JsonSerializer.Serialize(new {demo,Industry=standard.Str("industry"),Item=standard.Str("item"),Stage=standard.Str("stage")}));
                if(!await db.Exists("select 1 from lab_live where operation=@publication",new {r.Publication}))
                    throw new Rule("标准已更新或停用，请重新选择",409);
            }
            spec=standard["protocol"]!.Deserialize<LabProtocol>(Web)!;
            progress=LabProgress.New;
            if(!await db.Exists("select 1 from lines where id=@line",new{line}))throw new Rule("无效产线");
            await db.Exec("""
                insert into lab_samples(operation,rehearsal,code,line,publication,lot,location,quantity,unit,actor,note)
                values(@sample,@demo,@code,@line,@publication,@lot,@location,@qty,@unit,@login,@note)
                """,new {sample,demo,r.Code,line,r.Publication,r.Lot,r.Location,qty=LabProtocol.Number(r.Quantity),r.Unit,user.Login,r.Note});
            if(bound && r.Retest)
                await db.Exec("""
                    insert into bulk_moves(operation,source,revision,action,vessel,kg,sample,actor,note,signature)
                    select @sample,@batch,(select max(revision)+1 from bulk_moves where source=@batch),
                      '到期复检',c.vessel,b.kg,@sample,@login,@note,@signature
                    from bulk_lots b join industry_logs c on c.batch=b.source and c.action='清场' where b.source=@batch
                    """,new{sample,r.Batch,user.Login,r.Note,signature});
            else if(bound)await db.Exec("""
                insert into industry_logs(operation,batch,action,sample,actor,note,signature)
                values(@sample,@batch,@stage,@sample,@login,@note,@signature)
                """,new {sample,r.Batch,stage=standard.Str("stage"),user.Login,r.Note,signature});
            created=DateTimeOffset.Parse(await db.Scalar("select to_jsonb(created)#>>'{}' from lab_samples where operation=@sample",new{sample}));
        }
        else
        {
            sample=Guid.Parse(current.Str("operation"));
            created=DateTimeOffset.Parse(current.Str("created"));
            spec=current["protocol"]!.Deserialize<LabProtocol>(Web)!;
            var now=DateTimeOffset.Parse(await db.Scalar("select to_jsonb(clock_timestamp())#>>'{}'"));
            progress=current["progress"]!.Deserialize<LabProgress>(Web)!.Move(spec,r.Action,r.Point,r.Value,r.Evidence,
                user.Login,current.Flag("measured"),created,now,bound);
            if(r.Point>0)reading=progress.Readings.Single(x=>x.Point==r.Point);
        }
        scope.Require(permission,line);
        var revision=r.Revision+1;
        await db.Exec("""
            insert into lab_events(operation,sample,revision,action,reading,progress,due,actor,note,signature)
            values(@id,@sample,@revision,@action,@reading::jsonb,@progress::jsonb,@due::timestamptz,@login,@note,@signature)
            """,new {r.Id,sample,revision,r.Action,reading=reading==null?null:JsonSerializer.Serialize(reading,Web),
            progress=JsonSerializer.Serialize(progress,Web),due=progress.NextDue(spec,created)?.ToUniversalTime(),user.Login,r.Note,signature});
        await tx.CommitAsync(ct);
        return new {revision,state=progress.Disposed?"已处置":progress.Phase};
    }
}
