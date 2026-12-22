namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;

sealed class SopDesk(NpgsqlDataSource source,bool demo)
{
    sealed record Scope(int[]? Lines,bool Edit,bool Review,bool Sign,bool First,DateTimeOffset? Until)
    {
        public bool Allows(int line)=>Lines==null || Lines.Contains(line);
    }

    async Task<Scope> Access(Db db,Staff staff,bool write)
    {
        if(!await staff.Valid(db,demo,write))throw AccessProfile.Denied();
        var profile=staff.Role=="custom"?await ScopedAccess.Load(db,staff):null;
        var now=DateTimeOffset.UtcNow;
        if(!WorkspaceMenu.Visible("sop",staff.Role,profile,now))throw AccessProfile.Denied();
        DateTimeOffset? until=null;
        bool Can(string key)
        {
            try
            {
                if(profile==null)Permissions.Authorize(staff.Role,key);
                else
                {
                    var end=profile.Authorize(key,now).Until;
                    if(end!=null && (until==null || end<until))until=end;
                }
                return true;
            }
            catch(Rule){return false;}
        }
        return new(profile?.Lines,Can("sopEdit"),Can("sopReview"),Can("sopSign"),Can("sopFirst"),until);
    }

    public async Task<JsonObject> Read(Staff staff,int line,string batch,string device,long doc,string q,long before,long history,bool omitMedia,CancellationToken ct)
    {
        if(line<0 || doc<0 || before<0 || history<0 || q.Length>96 || batch.Length>100 || device.Length>32)
            throw new Rule("请核对作业指导书查询条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        var scope=await Access(db,staff,false);
        if(line>0 && !scope.Allows(line))throw AccessProfile.Denied();
        var args=new {line,batch,device,doc,omitMedia,q=q.Trim(),before,history,staff.Login,stamp=staff.Version,
            allLines=scope.Lines==null,lines=scope.Lines??[],edit=scope.Edit,review=scope.Review,first=scope.First,
            manage=scope.Edit || scope.Review,supervise=scope.Edit || scope.Review || scope.First};
        var result=await db.Get("""
            with visible as (
                select l.id,l.name from lines l where @allLines or l.id=any(@lines)
            ), library as (
                select d.id,d.title,d.line,d.station,d.product,d.process,d.version,d.status,d.author,d.created,
                  d.revision,d.first_piece,d.qualification,d.mime,d.bytes,d.withdraw,
                  exists(select from sop_published p where p.id=d.id and not p.withdraw) live
                from sop_library d join visible l on l.id=d.line
                where (@line=0 or d.line=@line) and (@manage or d.status='批准')
                  and (@before=0 or d.id<@before)
                  and strpos(lower(concat_ws(' ',d.title,d.product,d.station,d.process,'SOP-'||d.id)),lower(@q))>0
                order by d.id desc limit 21
            )
            select coalesce((select json_agg(v order by id) from visible v),'[]') lines,
              coalesce((select json_agg(x order by x.line,x.device) from andon_stations x join visible v on v.id=x.line),'[]') stations,
              coalesce((select json_agg(p order by code) from (select code,name from products where @edit) p),'[]') products,
              coalesce((select json_agg(d order by id desc) from library d),'[]') items,
              coalesce((select json_agg(x order by x.line,x.batch,x.device,x.doc) from (
                select d.line,b.code batch,b.wo,k.device,k.doc,d.title,d.version,d.process,d.station,d.first_piece,d.qualification,
                  d.product,d.author,case when r.stamp=@stamp then r.state end state,case when r.stamp=@stamp then r.step end step,coalesce(r.revision,0) revision,
                  not d.qualification or exists(select from sop_skill(@login,d.line,d.station)) qualified
                from sop_bindings k join batches b on b.code=k.batch join sop_docs d on d.id=k.doc join visible v on v.id=d.line
                left join sop_runs r on r.doc=k.doc and r.batch=b.code and r.device=k.device and r.subject=@login
                where b.state='生产中' and (@batch='' or b.code=@batch) and (@device='' or k.device=@device)
                  and (@line=0 or d.line=@line)
              ) x),'[]') work,
              coalesce((select json_agg(x order by updated) from (
                select r.doc,r.batch,r.device,r.revision,r.subject,d.line,d.title,d.station,d.process,d.version,r.updated
                from sop_runs r join sop_docs d on d.id=r.doc join visible v on v.id=d.line join batches b on b.code=r.batch
                where @first and r.state='待首件' and b.state='生产中' and r.subject<>@login
                  and (@line=0 or d.line=@line) order by r.updated limit 100
              ) x),'[]') pending
            """,args);
        result["permissions"]=JsonSerializer.SerializeToNode(new {scope.Edit,scope.Review,scope.Sign,scope.First},JsonSerializerOptions.Web);
        if(doc>0)
        {
            var item=await db.One("""
                select d.*,case when not @omitMedia then encode(m.content,'base64') end media,
                  exists(select from sop_published p where p.id=d.id and not p.withdraw) live
                from sop_library d left join sop_media m on m.doc=d.id
                where d.id=@doc and (@allLines or d.line=any(@lines)) and (@manage or d.status='批准')
                """,args)??throw AccessProfile.Denied();
            result["document"]=item;
            result["events"]=JsonNode.Parse(await db.Scalar("""
                select coalesce(json_agg(x order by id desc),'[]') from (
                  select id,action,actor,subject,device,batch,step,note,created,revision,skill from sop_events
                  where doc=@doc and (@history=0 or id<@history) and (@supervise or batch is null or subject=@login)
                  order by id desc limit 21
                ) x
                """,args));
        }
        return result;
    }

    static async Task<long> Draft(Db db,SopCommand r,string actor)
    {
        InstructionRun.Validate(r.Process,r.Title,r.Steps);
        if(r.Revision!=0 || r.CopyMedia<0 || r.CopyMedia>0 && (r.CopyMedia!=r.Doc || r.Media!=""))
            throw new Rule("请从原指导书发起修订");
        await db.Exec("select pg_advisory_xact_lock(580001,@line)",r);
        var old=await db.One("""
            select id,version,status,author from sop_library where line=@line and station=@station
             and product=@product and process=@process order by version desc limit 1
            """,r);
        if((old?.Num("id")??0)!=r.Doc || old?.Str("status")=="待审")
            throw new Rule("请从该工位产品工序的最新版本修订，待审中不可修改",409);
        if(r.Withdraw && !await db.Exists("""
            select 1 from sop_published where line=@line and station=@station and product=@product and process=@process and not withdraw
            """,r))throw new Rule("没有可停用的生效版本");
        var id=await db.Scalar("""
            insert into sop_docs(line,station,product,process,version,recipe,title,steps,qualification,first_piece,withdraw,author)
            select @line,@station,p.code,@process,@version,sop_recipe(p.bom,p.rules),@title,@steps::jsonb,
              @qualification,@firstPiece,@withdraw,@actor
            from products p where p.code=@product and (@withdraw or exists(
              select 1 from andon_stations where line=@line and station=@station)) returning id
            """,new {r.Line,r.Station,r.Product,r.Process,r.Title,r.Qualification,r.FirstPiece,r.Withdraw,
                actor,steps=JsonSerializer.Serialize(r.Steps),version=(old?.Int("version")??0)+1});
        if(id=="")throw new Rule("工位或产品无效");
        var doc=long.Parse(id);
        if(r.CopyMedia!=0)
        {
            if(await db.Exec("insert into sop_media select @doc,mime,content from sop_media where doc=@copyMedia",new {doc,r.CopyMedia})!=1)
                throw new Rule("原版没有此附件");
        }
        else if(r.Media!="" || r.Mime!="")
        {
            byte[] content;
            try { content=Convert.FromBase64String(r.Media); }
            catch(FormatException){throw new Rule("附件内容无效");}
            InstructionRun.Media(r.Mime,content);
            await db.Exec("insert into sop_media values(@doc,@mime,@content)",new {doc,r.Mime,content});
        }
        return doc;
    }
    public async Task<object> Apply(Staff staff,TerminalIdentity terminal,SopCommand r,CancellationToken ct)
    {
        if(r.Id==Guid.Empty || r.Line<=0 || r.Doc<0 || r.Revision<0 || r.Step<0 ||
           r.Note==null || r.Note.Length>300 || r.Media==null || r.Mime==null || r.Batch==null || r.Device==null ||
           (r.Action is "save" or "reject" or "approve" or "pass" or "fail" && string.IsNullOrWhiteSpace(r.Note)))
            throw new Rule("请核对操作信息，变更和审核请填写说明");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn, ct);
        var scope=await Access(db,staff,true);
        var review=r.Action is "pass" or "fail";
        var execute=review || r.Action is "sign" or "check";
        if(!scope.Allows(r.Line) || !(r.Action switch {
            "save" or "submit"=>scope.Edit,"approve" or "reject"=>scope.Review,
            "pass" or "fail"=>scope.First,"sign" or "check"=>scope.Sign,_=>false
        }))throw AccessProfile.Denied();
        var actor=staff.Login;
        var signature=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(r)));
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(@key,580))",new {key=r.Id.ToString()});
        var prior=await db.One("select doc,revision,signature,actor from sop_events where operation=@id",new {r.Id});
        if(prior!=null)
        {
            if(prior.Str("signature")!=signature || prior.Str("actor")!=actor)throw new Rule("操作号已使用",409);
            return new {doc=prior.Num("doc"),revision=prior.Int("revision")};
        }
        long doc=r.Doc;
        var revision=r.Revision+1;
        var step=0;
        var label="草稿";
        var subject=review?r.Subject:actor;
        var skill="";
        if(r.Action=="save")doc=await Draft(db,r,actor);
        else if(!execute)
        {
            await db.Exec("select pg_advisory_xact_lock(580001,@line)",new {r.Line});
            var item=await db.Get("""
                select d.author,d.status,d.revision,d.withdraw,d.recipe=sop_recipe(p.bom,p.rules) matches,
                 exists(select 1 from andon_stations s where s.line=d.line and s.station=d.station) configured
                from sop_library d join products p on p.code=d.product where d.id=@doc and d.line=@line and not exists(
                  select 1 from sop_docs x where (x.line,x.product,x.station,x.process)=(d.line,d.product,d.station,d.process)
                   and x.version>d.version)
                """,new {doc,r.Line});
            if(item.Int("revision")!=r.Revision)throw new Rule("版本已变化",409);
            label=InstructionRun.Review(r.Action,item.Str("status"),item.Str("author"),actor);
            if(r.Action=="approve" && !item.Flag("withdraw") && (!item.Flag("matches") || !item.Flag("configured")))
                throw new Rule("工位或配方已变化，请驳回并重新修订",409);
        }
        else
        {
            if(string.IsNullOrWhiteSpace(subject) || r.Device.Length==0 || r.Batch.Length==0)
                throw new Rule("请指定批次、设备及操作人");
            var args=new {doc,r.Batch,r.Device,r.Line,subject};
            if(!review)await Terminals.Check(db,staff,terminal,"feed",
                new JsonObject {["batch"]=r.Batch,["device"]=r.Device,["terminal"]=terminal.Browser});
            var binding=await db.Get("""
                select d.station,d.first_piece,d.qualification,jsonb_array_length(d.steps) n,b.wo
                from sop_bindings k join sop_docs d on d.id=k.doc join batches b on b.code=k.batch
                where k.doc=@doc and k.device=@device and k.batch=@batch and d.line=@line
                  and b.state='生产中' for no key update of b
                """,args);
            await new ProductionRepository(db).RequireRunningLine(binding.Str("wo"));
            var old=await db.One("""
                select * from sop_runs where doc=@doc and device=@device and batch=@batch and subject=@subject for update
                """,args);
            var stamp=review?old?.Str("stamp")??"":staff.Version;
            var reset=old!=null && stamp!=old.Str("stamp");
            if(binding.Flag("qualification") && r.Action!="fail")
            {
                skill=await db.Scalar("select evidence from sop_skill(@subject,@line,@station)",
                    new {subject,r.Line,station=binding.Str("station")});
                if(skill=="")throw new Rule("缺少本工位有效的独立或带教资格",403);
            }
            var previous=new InstructionRun(reset?"":old?.Str("state")??"",(int)(old?.Num("step")??0),old?.Int("revision")??0);
            var next=previous.Advance(r.Action,r.Revision,r.Step,binding.Int("n"),binding.Flag("first_piece"),actor,subject);
            label=r.Action switch {"sign"=>"学习签收","check"=>"步骤确认","pass"=>"首件通过",_=>"首件退回"};
            step=next.Step;
            await db.Exec("""
                insert into sop_runs(batch,device,doc,subject,stamp,revision,step,state)
                values(@batch,@device,@doc,@subject,@stamp,@revision,@step,@state)
                on conflict(batch,device,doc,subject) do update set revision=excluded.revision,step=excluded.step,
                  state=excluded.state,stamp=excluded.stamp,updated=clock_timestamp()
                """,new {r.Batch,r.Device,doc,subject,stamp,revision,step,next.State});
        }
        await db.Exec("""
            insert into sop_events(operation,signature,doc,action,actor,subject,batch,device,revision,step,note,skill)
            values(@id,@signature,@doc,@label,@actor,@subject,nullif(@batch,''),@device,@revision,@step,@note,nullif(@skill,''));
            select pg_notify('hegu_change',current_schema())
            """,new {r.Id,signature,doc,label,actor,subject,batch=execute?r.Batch:"",device=execute?r.Device:"",revision,step,note=r.Note.Trim(),skill});
        if(scope.Until<=DateTimeOffset.UtcNow)throw AccessProfile.Denied();
        await tx.CommitAsync(ct);
        return new {doc,revision};
    }
}
