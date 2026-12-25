namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed class IndustryStore(NpgsqlDataSource source,bool demo)
{
    static readonly JsonSerializerOptions Web=new(JsonSerializerDefaults.Web);

    public async Task<object> Read(Staff user,int before,CancellationToken ct)
    {
        if(user.Role!="admin")throw AccessProfile.Denied();
        if(before<0)throw new Rule("请核对记录游标");
        await using var conn=await source.OpenConnectionAsync(ct);
        var db=new Db(conn,ct);
        if(!await user.Valid(db,demo,false))throw AccessProfile.Denied();
        var board=await db.Get("""
            select site factory,name,
                (select to_jsonb(p) from industry_profiles p where rehearsal=@demo order by revision desc limit 1) latest,
                (select to_jsonb(p) from industry_profiles p where rehearsal=@demo and action='发布'
                    order by revision desc limit 1) published,
                (select count(*) from orders where state='生产中') running,
                (select count(*) from batches where state='待放行') waiting,
                (select count(*) from grants where active) grants,
                coalesce((select jsonb_agg(h order by revision desc) from (
                    select revision,action,actor,note,profile,snapshot,source_revision,release,created
                    from industry_profiles where rehearsal=@demo and (@before=0 or revision<@before)
                    order by revision desc limit 21) h),'[]') history
            from group_identity
            """,new{demo,before});
        var history=board["history"]!.AsArray();
        board["more"]=history.Count>20;
        if(history.Count>20)history.RemoveAt(20);
        return new {board,demo,release=MesRelease.Version,templates=IndustryCatalog.Templates,
            modes=IndustryCatalog.Modes,
            variants=IndustryCatalog.Templates.SelectMany(t=>IndustryCatalog.Modes.Select(mode=>{
                var plan=IndustryCatalog.Resolve(new(t.Code,mode,t.Units[0],[]));
                return new {t.Code,mode,plan.Modules,plan.Pending};
            })),production=IndustryCatalog.Production,defaults=IndustryCatalog.Default};
    }

    public async Task<object> Change(Staff user,IndustryRequest request,CancellationToken ct)
    {
        if(user.Role!="admin")throw AccessProfile.Denied();
        var selection=IndustryConfiguration.Validate(request);
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn,ct);
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(current_schema()::text,7601))");
        if(!await user.Valid(db,demo,true))throw AccessProfile.Denied();
        if(await db.Scalar("select site from group_identity")!=request.Factory)
            throw new Rule("工厂已变化，请重新加载本厂配置",409);
        var args=new {demo,operation=request.Id,actor=user.Login,request.Revision,request.Action,
            note=request.Note.Trim(),request.Source,profile=JsonSerializer.Serialize(selection,Web)};
        var prior=await db.One("""
            select rehearsal=@demo and actor=@actor and revision=@revision+1 and action=@action and
                note=@note and source_revision=@source and (@action<>'保存' or profile=@profile::jsonb) same
            from industry_profiles where operation=@operation
            """,args);
        if(prior!=null)
        {
            if(!prior.Flag("same"))throw new Rule("该操作号已经使用",409);
            return new {revision=request.Revision+1};
        }
        var last=await db.One("""
            select revision,action,actor,profile,snapshot from industry_profiles
            where rehearsal=@demo order by revision desc limit 1
            """,args);
        var current=last==null ? new IndustryChange(0,"","") :
            new IndustryChange(last.Int("revision"),last.Str("action"),last.Str("actor"));
        current.Validate(user.Login,request.Action,request.Revision,request.Source);
        var original=last;
        if(request.Action=="恢复")
        {
            if(request.Source==0)selection=IndustryCatalog.Default;
            else original=await db.One("""
                select profile,snapshot from industry_profiles
                where rehearsal=@demo and revision=@source and action='发布'
                """,args) ?? throw new Rule("只能恢复本厂已发布方案",409);
        }
        // Review the exact submitted snapshot. A template update cannot silently change a pending plan.
        selection??=original!["profile"]!.Deserialize<IndustrySelection>(Web)!;
        var snapshot=original?["snapshot"];
        if(request.Action is "保存" or "恢复" or "发布")
        {
            var resolved=JsonSerializer.SerializeToNode(IndustryCatalog.Resolve(selection),Web)!;
            if(request.Action=="发布" && !JsonNode.DeepEquals(resolved,snapshot))
                throw new Rule("行业模板已变更，请退回后重新配置",409);
            snapshot=resolved;
        }
        var revision=current.Revision+1;
        await db.Exec("""
            insert into industry_profiles(rehearsal,revision,operation,action,actor,note,source_revision,profile,snapshot,release)
            values(@demo,@revision,@operation,@action,@actor,@note,@source,@profile::jsonb,@snapshot::jsonb,@release)
            """,new{demo,revision,args.operation,args.Action,args.actor,args.note,args.Source,
                profile=JsonSerializer.Serialize(selection,Web),snapshot=snapshot!.ToJsonString(),release=MesRelease.Version});
        await tx.CommitAsync(ct);
        return new {revision};
    }
}
