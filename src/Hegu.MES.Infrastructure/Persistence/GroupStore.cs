namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

sealed partial class GroupStore(Db db):IGroup
{
    // The only interpolated identifiers are quoted by PostgreSQL from the registry.
    string hub="",site="",actor="",operation="";
    bool head,admin;
    async Task<string> Site(string destination)
    {
        if(!head)throw AccessProfile.Denied();
        var siteSchema=await db.Scalar($"""
            select quote_ident(space) from {hub}.group_nodes n where code=@destination and space is not null
             and (@admin or code=@site or exists(select 1 from {hub}.group_rights
                where login=@actor and site=n.code and enabled))
            """,new{destination,admin,site,actor});
        if(siteSchema=="")throw AccessProfile.Denied();
        return siteSchema;
    }

    public async Task<JsonObject> Execute(string action,IOperationRequest input,Staff staff,DateOnly? day)
    {
        var identity=await db.Get("select quote_ident(hub) hub,site,hub=current_schema() head from group_identity");
        hub=identity.Str("hub");site=identity.Str("site");head=identity.Flag("head");
        actor=staff.Login;admin=staff.Role=="admin";operation=input.Id.Trim();
        if(head)await db.Exec("select pg_advisory_xact_lock(hashtextextended(@hub,35001))",new{hub});
        switch(input)
        {
            case GroupNodeRequest r:
                if(!admin||!head)throw AccessProfile.Denied();
                return await Create(r);
            case FactoryGrantRequest r:
                if(!admin||!head)throw AccessProfile.Denied();
                if(!await db.Exists("select 1 from users where login=@login and role_key<>'admin'",new{r.Login})
                    && !(staff.IsDemo && People.Roles.ContainsKey(r.Login) && r.Login!="admin"))
                    throw new Rule("请填写总部已存在的非管理员账号");
                if(await db.Exec("""
                    insert into group_access(login,site,revision,enabled,actor,note,operation)
                    select @login,code,@revision+1,@enabled,@actor,@note,@operation from group_nodes
                     where code=@destination and space is not null and code<>'MAIN'
                     and @revision=coalesce((select revision from group_rights where login=@login and site=@destination),0)
                    """,new{r.Login,r.Destination,r.Revision,r.Enabled,actor,r.Note,operation})!=1)
                    throw new Rule("工厂或授权版本不符，请刷新",409);
                return new(){["ticket"]=r.Login+" · "+r.Destination,["revision"]=r.Revision+1};
            case GroupCatalogRequest r:
                await Site(r.Destination);
                var catalog=await Catalog(r.Code,r.Recipe==true);
                return await Send("标准",site,r.Destination,catalog,r.Note);
            case GroupPlanRequest r:
                var target=await Site(r.Destination);
                var recipe=await Catalog(r.Product,true);
                await Match(target,recipe);
                var plan=new JsonObject {["product"]=r.Product,["line"]=r.Line,["day"]=day!.Value.ToString("yyyy-MM-dd"),
                    ["boxes"]=r.Boxes,["recipe"]=recipe};
                await Capacity(target,plan,false);
                return await Send("计划",site,r.Destination,plan,r.Note);
            case GroupRouteRequest r:
                var origin=await Site(r.Origin);
                var dest=await Site(r.Destination);
                var item=await db.Get($"""
                    select to_jsonb(a) material from {origin}.materials a join {dest}.materials b using(code)
                    where a.code=@material and to_jsonb(a)=to_jsonb(b)
                    """,new{r.Material});
                item["amount"]=r.Amount;
                return await Send("调拨",r.Origin,r.Destination,item,r.Note);
            case GroupShipRequest r:
                return await Step(action,r.Ticket,r.Revision,r.Reject==true,r.Note,r.SourceLot);
            case GroupDecisionRequest r:
                return await Step(action,r.Ticket,r.Revision,r.Reject==true,r.Note,null);
            default:throw new Rule("集团操作无效");
        }
    }

    async Task<JsonObject> Create(GroupNodeRequest r)
    {
        string? space=r.Factory==true?"plant_"+Guid.NewGuid().ToString("N"):null;
        if(await db.Exec("""
            insert into group_nodes(code,name,parent,space,actor,note)
            select @code,@name,code,@space,@actor,@note from group_nodes where code=@parent and space is null
            on conflict do nothing
            """,new{r.Code,name=r.Name.Trim(),r.Parent,space,actor,r.Note})!=1)
            throw new Rule("组织编码重复或上级不是组织",409);
        if(space!=null)
        {
            var path=await db.Scalar("select current_setting('search_path')");
            await db.Exec($"create schema {space}");
            await db.Exec("select set_config('search_path',@space,true)",new{space});
            await SchemaMigration.Upgrade(db);
            await db.Exec("""
                update group_identity set site=@code,name=@name,hub=@central
                """,new{r.Code,name=r.Name.Trim(),central=await db.Scalar($"select hub from {hub}.group_identity")});
            // Flush deferred triggers in their own schema before restoring the caller's search path.
            await db.Exec("set constraints all immediate");
            await db.Exec("select set_config('search_path',@path,true)",new{path});
            await db.Exec("set constraints all deferred");
        }
        return new(){["ticket"]=r.Code};
    }

    async Task<JsonObject> Send(string kind,string origin,string destination,JsonObject payload,string note)
    {
        if(origin==destination)throw new Rule("目标必须为其他工厂");
        var ticket="G-"+Guid.NewGuid().ToString("N")[..16].ToUpperInvariant();
        await db.Exec("""
            insert into group_documents(ticket,kind,origin,destination,payload,actor,note,operation)
            values(@ticket,@kind,@origin,@destination,@json::jsonb,@actor,@note,@operation)
            """,new{ticket,kind,origin,destination,json=payload.ToJsonString(),actor,note,operation});
        return new(){["ticket"]=ticket};
    }

    async Task<JsonObject> Step(string action,string ticket,int revision,bool reject,string note,string? sourceLot)
    {
        var args=new{ticket,site};
        if(!await db.Exists($"""
            select 1 from {hub}.group_documents where ticket=@ticket and
              (destination=@site or (origin=@site and kind='调拨')) for update
            """,args))throw AccessProfile.Denied();
        var doc=await db.Get($"select * from {hub}.group_board where ticket=@ticket",args);
        if(head){await Site(doc.Str("origin"));await Site(doc.Str("destination"));}
        if(doc.Num("revision")!=revision)throw new Rule("单据已处理，请刷新后核对",409);
        var status=GroupWorkflow.Next(doc.Str("kind"),doc.Str("status"),action,doc.Str("origin")==site,doc.Str("destination")==site,reject);
        var body=doc["payload"]!.AsObject();
        JsonObject result=new();
        if(!reject)switch(action)
        {
            case "groupImport":
                await Import(body);
                break;
            case "groupAccept":
                var recipe=body["recipe"]!.AsObject();
                await Match(hub,recipe);
                await Match(await db.Scalar("select quote_ident(current_schema())"),recipe);
                await Capacity("",body,true);
                var wo="MO-"+ticket;
                await new PlanningRepository(db).Schedule(wo,body.Str("product"),body.Int("line"),
                    DateOnly.ParseExact(body.Str("day"),"yyyy-MM-dd"),body.Int("boxes"),null);
                result["wo"]=wo;
                break;
            case "groupShip": result=await Ship(body,sourceLot!);break;
            case "groupReceive": result=await Receive(doc);break;
            case "groupBack": result=await Return(doc);break;
        }
        await db.Exec($"""
            insert into {hub}.group_steps(ticket,revision,status,site,operation,actor,note,payload)
            values(@ticket,@revision+1,@status,@site,@operation,@actor,@note,@json::jsonb)
            """,new{ticket,revision,status,site,operation,actor,note,json=result.ToJsonString()});
        result["ticket"]=ticket;result["status"]=status;
        return result;
    }

    async Task<JsonObject> Catalog(string code,bool recipe)
    {
        if(!recipe)return await db.Get("select code,jsonb_build_array(to_jsonb(m)) materials from materials m where code=@code",new{code});
        var data=await db.Get("select * from group_recipes where code=@code",new{code});
        var product=data["product"]!.AsObject();
        var rules=product["rules"]!.AsObject();
        if(rules["plmVersion"]!=null||rules.Flag("plmStopped")||rules["wipMaterial"]!=null||
            data["materials"]==null||product["bom"]!.AsArray().Count!=data["materials"]!.AsArray().Count)
            throw new Rule("请使用完整的普通成品配方，受控研发或半成品需在目标工厂单独审核");
        return data;
    }
    async Task Match(string schema,JsonObject data)
    {
        if(!await db.Exists($"select 1 from {schema}.group_recipes r where code=@code and to_jsonb(r)=@json::jsonb",
            new{code=data.Str("code"),json=data.ToJsonString()}))
            throw new Rule("集团与工厂配方或物料不一致，请先核对并下发标准",409);
    }
    async Task Import(JsonObject body)
    {
        if(body["product"]!=null)await Match(hub,body);
        else if(!await db.Exists($"select 1 from {hub}.materials m where code=@code and to_jsonb(m)=@material::jsonb",
            new{code=body.Str("code"),material=body["materials"]![0]!.ToJsonString()}))throw new Rule("总部物料已变化",409);
        foreach(var item in body["materials"]!.AsArray())
        {
            var material=item!.ToJsonString();
            await db.Exec("insert into materials select * from jsonb_populate_record(null::materials,@material::jsonb) on conflict do nothing",new{material});
            if(!await db.Exists("select 1 from materials m where code=@code and to_jsonb(m)=@material::jsonb for share",
                new{code=item["code"]!.ToString(),material}))throw new Rule("同编码物料已存在且定义不同，整单未应用",409);
        }
        if(body["product"]!=null)
        {
            await new Development(db).ReserveCode(body.Str("code"));
            await db.Exec("insert into products select * from jsonb_populate_record(null::products,@json::jsonb) on conflict do nothing",
                new{json=body["product"]!.ToJsonString()});
            await Match(await db.Scalar("select quote_ident(current_schema())"),body);
        }
    }

    async Task Capacity(string schema,JsonObject plan,bool local)
    {
        var prefix=local?"":schema+".";
        var args=new{line=plan.Int("line"),day=DateOnly.ParseExact(plan.Str("day"),"yyyy-MM-dd"),boxes=plan.Int("boxes")};
        if(local)await db.Exec("lock table orders,line_capacity in share row exclusive mode");
        if(!await db.Exists($"""
            select 1 from {prefix}line_capacity c where c.line=@line and c.day=@day and c.day>=current_date
              and c.boxes>=@boxes+coalesce((select sum(o.plan) from {prefix}orders o where o.line=c.line and o.day=c.day
              and o.state in ('待开工','生产中','已完工')),0)
            """,args))throw new Rule("请核对排产日期、已配置日产能和剩余箱数",409);
    }
}
