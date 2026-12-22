namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed class ExtensionStore(NpgsqlDataSource source,bool demo)
{
    static readonly JsonSerializerOptions Wire=new(JsonSerializerDefaults.Web);
    static ExtensionForm Parse(JsonNode node)=>node.Deserialize<ExtensionForm>(Wire)!;
    static Rule Stale()=>new("配置已变化，请刷新并核对当前版本",409);

    async Task<string[]> Roles(Db db,Staff staff,bool write)
    {
        if(!await staff.Valid(db,demo,write)) throw AccessProfile.Denied();
        if(staff.Role!="custom") return [staff.Role];
        var access=await ScopedAccess.Load(db,staff);
        var now=DateTimeOffset.UtcNow;
        var grants=access.Roles.Where(r=>r.Menus.Contains("extensions") && (r.Until==null || r.Until>now));
        if(!grants.Any()) throw AccessProfile.Denied();
        if(write) access.Authorize("formSubmit",now);
        return grants.Where(r=>!write || r.Actions.Contains("formSubmit")).Select(r=>r.Template).Distinct().ToArray();
    }

    // A mapping belongs to one published source version in this factory.
    static async Task CheckLink(Db db,string code,ExtensionForm form)
    {
        if(form.Page?.Source is not { } link)return;
        var row=await db.One("""
            select v.definition from ext_forms f join ext_versions v on f.code=v.code and f.current_version=v.version
            where f.code=@code and f.enabled and v.version=@version for share of f
            """,new{link.Code,link.Version})??throw new Rule("关联对象不可用，请重新绑定本厂已发布版本",409);
        form.Page.CheckSource(code,form,Parse(row["definition"]!));
    }

    async Task Populate(Db db,Staff staff,ExtensionForm form,string number,Dictionary<string,string> values)
    {
        var link=form.Page!.Source!;
        var roles=await Roles(db,staff,false);
        var row=await db.One("""
            select e.payload from ext_entries e join ext_forms f on f.code=e.code
            join ext_versions v on v.code=f.code and v.version=f.current_version
            where f.enabled and f.code=@code and e.version=@version and v.version=e.version and e.number=@number
              and (@admin or (e.actor=@login and jsonb_exists_any(v.definition->'roles',@roles)))
            for share of f
            """,new{link.Code,link.Version,number,staff.Login,roles,admin=staff.Role=="admin"})
            ??throw new Rule("来源单据不可用，请核对权限、编号及来源版本",409);
        form.Page.Copy(values,row["payload"]!.Deserialize<Dictionary<string,string>>(Wire)!);
    }

    static async Task<JsonObject> Identity(Db db)=>await db.Get(
        "select site,quote_ident(hub) hub,hub=current_schema() head from group_identity");

    public async Task<object> Read(Staff staff,string? code,int? version,string? q,long? before,CancellationToken ct)
    {
        if(code!=null) ExtensionForm.Code(code);
        if(version is <1 || q?.Length>80 || before is <1) throw new Rule("查询条件无效");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn);
        var roles=await Roles(db,staff,false);
        var admin=staff.Role=="admin";
        var site=await Identity(db);
        var hub=site.Str("hub");
        var args=new {admin,roles,code=code??"",staff.Login,q=q?.Trim()??"",before=before??0,version=version??0};
        var data=await db.Get("""
            select (select coalesce(jsonb_agg(jsonb_build_object(
                'code',f.code,'version',v.version,'title',v.definition->>'title','menu',v.definition->>'menu',
                'section',v.definition->>'section','style',v.definition->'page'->>'style')
                order by v.definition->>'section',(v.definition->>'sort')::int,f.code),'[]')
              from ext_forms f join ext_versions v on f.code=v.code and f.current_version=v.version
              where f.enabled and v.definition->'page'->>'style' is not null
                and (@admin or jsonb_exists_any(v.definition->'roles',@roles))) apps,
              coalesce(jsonb_agg(jsonb_build_object('code',code,'version',current_version,
                'enabled',enabled,'draft',draft is not null,'menu',spec->>'menu','title',spec->>'title',
                'section',spec->>'section','sort',(spec->>'sort')::int,'revision',revision,
                'inherited',inherited,'app',spec->'page'->>'style') order by spec->>'section',(spec->>'sort')::int,code),'[]') menus
            from (select f.*,case when @admin then coalesce(f.draft,v.definition) else v.definition end spec
              from ext_forms f left join ext_versions v on v.code=f.code and v.version=f.current_version
              where @admin or (f.enabled and jsonb_exists_any(v.definition->'roles',@roles))) m
            """,args);
        data["site"]=site.Str("site");
        data["head"]=site.Flag("head");
        data["admin"]=admin;
        if(admin && !site.Flag("head"))
        {
            var shared=await db.Get($"""
                select coalesce(jsonb_agg(jsonb_build_object('code',f.code,'version',v.version,
                    'title',v.definition->>'title') order by f.code),'[]') templates,
                    (jsonb_agg(v.definition) filter(where f.code=@code))->0 standard
                from {hub}.ext_forms f join {hub}.ext_versions v on v.code=f.code and v.version=f.current_version
                where f.enabled and v.definition->>'share'='true'
                """,args);
            data["templates"]=shared["templates"]?.DeepClone();
            data["standard"]=shared["standard"]?.DeepClone();
        }
        if(code==null) return data;
        var form=await db.One("""
            select f.code,f.revision,f.current_version as version,f.enabled,v.definition,
                case when @admin then f.draft end draft, f.inherited
            from ext_forms f left join ext_versions v on v.code=f.code and v.version=f.current_version
            where f.code=@code and (@admin or (f.enabled and jsonb_exists_any(v.definition->'roles',@roles)))
            """,args);
        if(form==null && !admin) throw AccessProfile.Denied();
        data["form"]=form;
        if(form==null) return data;
        if(admin)
        {
            var versions=await db.Get("""
              select (select jsonb_agg(to_jsonb(t) order by version desc) from (
                  select version,actor,published,reason,inherited,restored from ext_versions
                  where code=@code order by version desc limit 100) t) history,
                (select definition from ext_versions where code=@code and version=@version) snapshot
              """,args);
            data["history"]=versions["history"]?.DeepClone();
            data["snapshot"]=versions["snapshot"]?.DeepClone();
        }
        if(form.Flag("enabled"))
        {
            try
            {
                var writers=await Roles(db,staff,true);
                data["writable"]=admin || Parse(form["definition"]!).AllowsWrite(writers);
            }
            catch(Rule denied) when(denied.Status==403) { data["writable"]=false; }
        }
        var records=await db.Get("""
            select coalesce(jsonb_agg(to_jsonb(t) order by id desc),'[]') items from (
              select e.id,e.number,e.reference,e.actor,e.version,e.created,e.payload,
                (select jsonb_object_agg(x->>'key',x->>'label') from jsonb_array_elements(v.definition->'fields') x) labels,
                case when v.definition->'page'->'source'->>'code' is null then v.definition->>'link'
                    else v.definition->'page'->'source'->>'code' end as link,
                v.definition->'page'->'groups' as groups,
                (select jsonb_build_object('state',r.state,'ticket',r.ticket,'code',r.code) from auto_runs r
                    where r.number=e.number) automation
              from ext_entries e join ext_versions v on e.code=v.code and e.version=v.version
              where e.code=@code and (@admin or e.actor=@login) and (@before=0 or e.id<@before)
                and (@q='' or strpos(lower(e.number||' '||e.reference||' '||e.actor),lower(@q))>0
                     or exists(select 1 from jsonb_each_text(e.payload) val where strpos(lower(val.value),lower(@q))>0))
              order by e.id desc limit 21) t
            """,args);
        data["items"]=records["items"]?.DeepClone();
        return data;
    }

    public async Task<object> Change(Staff staff,FormEdit edit,CancellationToken ct)
    {
        if(staff.Role!="admin") throw AccessProfile.Denied();
        ExtensionForm.Code(edit.Code);
        var reason=GovernancePolicy.Reason(edit.Note);
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn);
        await Roles(db,staff,true);
        var site=await Identity(db);
        var head=site.Flag("head");
        var hub=site.Str("hub");
        var key=new {edit.Code,edit.Version,staff.Login};
        // Lock creation as well as updates. A revision covers the shared draft and the active version.
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(current_schema()||'.form.'||@code,0))",key);
        var row=await db.One("select * from ext_forms where code=@code for update",key);
        if((row?.Int("revision")??0)!=edit.Revision) throw Stale();
        if(row==null)
        {
            if(edit.Op is not ("save" or "inherit")) throw Stale();
            await db.Exec("select pg_advisory_xact_lock(hashtextextended(current_schema()||'.ext.create',0))");
            if(await db.Exists("select 1 from ext_forms offset 199")) throw new Rule("本厂最多配置 200 张扩展表单");
            await db.Exec("insert into ext_forms(code,editor) values(@code,@login)",key);
        }
        int? sourceVersion=row?["inherited"]?.GetValue<int>();
        int? restored=null;
        var version=row?["current_version"]?.GetValue<int>()??0;
        var label=edit.Op switch
        {
            "save"=>"保存草稿","publish"=>"发布","rollback"=>"回滚发布","inherit"=>"继承总部模板",
            "pause"=>"停用","discard"=>"撤销草稿",_=>throw new Rule("未知的配置操作")
        };
        if(edit.Op=="discard")
        {
            if(version==0 || row!["draft"]==null) throw Stale();
            await db.Exec("""
                update ext_forms f set draft=null,inherited=v.inherited from ext_versions v
                where f.code=@code and v.code=f.code and v.version=f.current_version
                """,key);
        }
        else if(edit.Op=="pause")
        {
            if(!row!.Flag("enabled")) throw Stale();
            await db.Exec("update ext_forms set enabled=false where code=@code",key);
        }
        else
        {
            ExtensionForm design;
            if(edit.Op=="save") design=edit.Design??throw new Rule("缺少表单设计");
            else if(edit.Op=="inherit")
            {
                if(head) throw new Rule("总部不能继承自身模板");
                var shared=await db.One($"""
                    select v.definition from {hub}.ext_forms f join {hub}.ext_versions v
                      on f.code=v.code and f.current_version=v.version
                    where f.code=@code and v.version=@version and f.enabled and v.definition->>'share'='true'
                    for share of f
                    """,key)??throw Stale();
                design=Parse(shared["definition"]!) with {Share=false};
                sourceVersion=edit.Version;
            }
            else if(edit.Op=="rollback")
            {
                if(row!["draft"]!=null) throw new Rule("请先发布或撤销草稿，再回滚",409);
                var past=await db.One("select * from ext_versions where code=@code and version=@version",key)??throw Stale();
                design=Parse(past["definition"]!);
                restored=edit.Version;
                sourceVersion=past["inherited"]?.GetValue<int>();
            }
            else design=row!["draft"]!=null ? Parse(row["draft"]!) : throw Stale();
            design.Validate();
            await CheckLink(db,edit.Code,design);
            if(!head && design.Share) throw new Rule("仅总部可共享模板");
            var args=new {edit.Code,staff.Login,design=JsonSerializer.Serialize(design,Wire),sourceVersion,restored,
                reason,next=version+1};
            if(edit.Op is "publish" or "rollback")
            {
                await db.Exec("""
                    insert into ext_versions(code,version,definition,inherited,restored,actor,reason)
                    values(@code,@next,@design::jsonb,@sourceVersion,@restored,@login,audit_mask(@reason));
                    update ext_forms set draft=null,inherited=@sourceVersion,current_version=@next,enabled=true where code=@code
                    """,args);
                version++;
            }
            else await db.Exec("update ext_forms set draft=@design::jsonb,inherited=@sourceVersion where code=@code",args);
        }
        await db.Exec("""
            update ext_forms set editor=@login,changed=now(),revision=revision+1 where code=@code;
            insert into audit_trail(actor,kind,subject,target,reason,previous,current_value)
            values(@login,'变更',@label,@code,audit_mask(@reason),
              jsonb_build_object('revision',@revision),jsonb_build_object('revision',@revision+1,'version',@version))
            """,new{staff.Login,label="扩展表单 · "+label,edit.Code,reason,edit.Revision,version});
        await tx.CommitAsync(ct);
        return new {edit.Code,revision=edit.Revision+1,version,label};
    }

    public async Task<object> Trial(Staff staff,FormTrial trial,CancellationToken ct)
    {
        if(staff.Role!="admin") throw AccessProfile.Denied();
        await using var conn=await source.OpenConnectionAsync(ct);
        await Roles(new Db(conn),staff,false);
        var design=trial.Design??throw new Rule("请提供表单设计");
        design.Validate();
        return new {fields=design.Evaluate(trial.Values).Count};
    }

    public async Task<object> Submit(Staff staff,FormEntry entry,CancellationToken ct)
    {
        ExtensionForm.Code(entry.Code);
        if(entry.Id==Guid.Empty || entry.Version<1 || entry.Reference?.Length>100) throw new Rule("请核对请求标识、版本和关联编号");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn);
        var roles=await Roles(db,staff,true);
        var key=new {entry.Code,entry.Id,entry.Version,staff.Login,reference=entry.Reference?.Trim()??""};
        var row=await db.One("""
          select v.definition from ext_forms f join ext_versions v on v.code=f.code and v.version=f.current_version
          where f.enabled and f.code=@code and f.current_version=@version for share of f
          """,key)??throw Stale();
        var design=Parse(row["definition"]!);
        if(staff.Role!="admin" && !design.AllowsWrite(roles)) throw AccessProfile.Denied();
        if(entry.Values==null) throw new Rule("缺少单据内容");
        if(design.Page?.Source!=null) await Populate(db,staff,design,key.reference,entry.Values);
        var values=design.Evaluate(entry.Values);
        var payload=JsonSerializer.Serialize(values,Wire);
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(@id::text,0))",key);
        var replay=await db.One("""
            select number,actor=@login and code=@code and version=@version and reference=@reference
              and payload=@payload::jsonb as same from ext_entries where request_id=@id
            """,new{entry.Id,entry.Code,staff.Login,entry.Version,key.reference,payload});
        if(replay!=null)
        {
            if(!replay.Flag("same")) throw new Rule("请求标识已被使用",409);
            return new {number=replay.Str("number"),replayed=true};
        }
        var exists=design.Link switch
        {
            "工单"=>await db.Exists("select 1 from orders where code=@reference",key),
            "原料批号"=>await db.Exists("select 1 from lots where code=@reference",key),
            "成品批号"=>await db.Exists("select 1 from batches where code=@reference",key),
            _=>design.Page?.Source!=null || key.reference==""
        };
        if(!exists) throw new Rule("请核对本厂关联编号");
        var period=design.Period(DateTimeOffset.UtcNow);
        var serial=await db.Scalar("""
            insert into ext_sequences(prefix,period,counter) values(@prefix,@period,1)
            on conflict(prefix,period) do update set counter=ext_sequences.counter+1 returning counter
            """,new{design.Prefix,period});
        var number=design.Serial(period,long.Parse(serial));
        await db.Exec("""
            insert into ext_entries(request_id,code,version,number,actor,reference,payload)
            values(@id,@code,@version,@number,@login,@reference,@payload::jsonb);
            insert into audit_trail(actor,kind,subject,target)
            values(@login,'接口','扩展单据 · '||@code,@number)
            """,new{entry.Id,entry.Code,entry.Version,number,staff.Login,key.reference,payload});
        if(design.Page?.Source!=null)
            await db.Exec("insert into ext_relations(child,parent) values(@number,@reference)",new{number,key.reference});
        var ticket=await AutomationStore.Submitted(db,staff,entry,design,values,number,demo);
        await tx.CommitAsync(ct);
        return new {number,replayed=false,ticket};
    }
}

