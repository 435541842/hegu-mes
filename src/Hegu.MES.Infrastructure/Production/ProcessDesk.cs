namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;

sealed partial class ProcessDesk(NpgsqlDataSource source,bool demo)
{
    sealed record Scope(int[]? Lines,bool Edit,bool Publish,bool Run,bool Review,bool Stock,bool Approve,DateTimeOffset? Until)
    {
        public void Check(int line)
        {
            if(Lines!=null && !Lines.Contains(line) || Until<=DateTimeOffset.UtcNow)throw AccessProfile.Denied();
        }
    }

    async Task<Scope> Access(Db db,Staff staff,bool write)
    {
        if(!await staff.Valid(db,demo,write))throw AccessProfile.Denied();
        var profile=staff.Role=="custom"?await ScopedAccess.Load(db,staff):null;
        var now=DateTimeOffset.UtcNow;
        if(!WorkspaceMenu.Visible("process",staff.Role,profile,now))throw AccessProfile.Denied();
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
        var review=Can("processReview") && (staff.Role!="leader" || (staff.IsDemo
            ? await db.Exists("select 1 from settings where supervisor_enabled for share") : staff.Emergency));
        return new(profile?.Lines,Can("processEdit"),Can("processPublish"),Can("processRun"),review,Can("bulkStock"),Can("bulkApprove"),until);
    }

    public async Task<JsonObject> Read(Staff staff,int line,string product,string batch,string q,int before,CancellationToken ct)
    {
        if(line<0 || product.Length>100 || batch.Length>100 || q.Length>96 || before<0)throw new Rule("请核对工艺查询条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn,ct);
        var scope=await Access(db,staff,false);
        if(line>0)scope.Check(line);
        var args=new {demo,line,product,batch,before,q=q.Trim(),staff.Login,allLines=scope.Lines==null,
            lines=scope.Lines??Array.Empty<int>(),manage=scope.Edit || scope.Publish};
        var result=await db.Get("""
            with visible as (select id,name,config->>'stations' stations from lines where @allLines or id=any(@lines))
            select (select site from group_identity) factory,@login actor,
              coalesce((select json_agg(t) from (
                select d.line,d.product,d.industry,d.actor from industry_versions d join visible v on d.line=v.id
                where @manage and d.rehearsal=@demo and action='提交' and (@line=0 or line=@line)
                and not exists(select from industry_versions n where n.rehearsal=@demo and n.line=d.line and n.product=d.product
                  and n.revision>d.revision) order by d.created limit 60) t),'[]') activations,
              coalesce((select json_agg(v order by id) from visible v),'[]') lines,
              coalesce((select json_agg(t) from (
                select code,name from products where @manage and (code=@product or strpos(lower(code||' '||name),lower(@q))>0)
                order by (code=@product) desc,code limit 60) t),'[]') products,
              coalesce((select json_agg(t) from (
                select c.line,c.batch,c.product,c.version,c.state,c.position,c.stage->>'name' step
                from batches b join process_current c on b.code=c.batch join visible v on v.id=c.line
                where b.state='生产中' and (@line=0 or c.line=@line)
                order by c.line,c.batch limit 200) t),'[]') work,
              coalesce((select json_agg(t) from (
                select line,product,version,actor,retire from process_versions d join visible v on d.line=v.id
                where @manage and action='提交' and (@line=0 or line=@line)
                  and not exists(select from process_versions n where n.line=d.line and n.product=d.product and n.revision>d.revision)
                order by created limit 60) t),'[]') pending
            """,args);
        result["permissions"]=JsonSerializer.SerializeToNode(new {scope.Edit,scope.Publish,scope.Run,scope.Review},JsonSerializerOptions.Web);
        if(line>0 && product!="" && args.manage)
        {
            result["activation"]=await db.Get("""
                with v as (select revision,action,industry,plan,actor,note,created from industry_versions
                  where rehearsal=@demo and line=@line and product=@product)
                select (select to_jsonb(t) from (select * from v order by revision desc limit 1) t) latest,
                  (select to_jsonb(t) from (select * from v where action='发布' order by revision desc limit 1) t) live,
                  coalesce((select json_agg(t) from (select revision,action,industry,actor,note,created from v
                    order by revision desc limit 30) t),'[]') history
                """,args);
            result["design"]=await db.Get("""
                with versions as (
                    select revision,version,actor,note,created,action,retire,route,recipe
                    from process_versions where line=@line and product=@product
                )
                select (select to_jsonb(t) from (select * from versions order by revision desc limit 1) t) latest,
                  (select to_jsonb(t) from (select * from versions where action='发布' order by revision desc limit 1) t) live,
                  coalesce((select json_agg(t) from (
                    select revision,version,actor,note,created,action,retire,route->>'name' name
                    from versions order by revision desc limit 30) t),'[]') history
                """,args);
        }
        if(batch!="")
        {
            var current=await db.One("""
                with candidates as (
                  select @batch::text batch
                  union select source from bulk_moves where vessel=upper(@batch) or destination=upper(@batch)
                  union select batch from industry_batches where bulk=@batch
                  union select batch from industry_logs where vessel=upper(@batch)
                  union select l.batch from lab_bindings l join lab_samples s on s.operation=l.sample
                     where s.rehearsal=@demo and s.code=@batch
                )
                select c.*,b.state status,
                 (select created from process_records r where r.batch=c.batch and step=c.position and action='开始') started,
                 not exists(select from process_records r where r.batch=c.batch and step=c.position and action='记录' and actor=@login) independent
                from candidates k join process_current c on c.batch=k.batch join batches b on b.code=c.batch
                where not exists(select from industry_batches i join industry_versions v on v.operation=i.publication
                  where i.batch=c.batch and v.rehearsal<>@demo)
                  and (@allLines or c.line=any(@lines)) and (@line=0 or c.line=@line)
                order by (c.batch=@batch) desc,b.started desc limit 1
                """,args);
            if(current!=null)
            {
                batch=current.Str("batch");
                args=args with {batch=batch};
                current["industry"]=await db.One("""
                    select i.*,(select json_build_object('source',l.source,'issued',l.issued,'remaining',l.remaining,
                         'used',l.used,'deadline',w.deadline,'expired',w.deadline<=clock_timestamp())
                       from bulk_lines l join bulk_windows w using(source) where l.batch=i.batch) managed,
                       (select json_agg(t) from (
                       select action,actor,note,evidence,created from industry_logs where batch=@batch order by created) t) logs,
                       (select jsonb_object_agg(material,net) from batch_usage where batch=@batch) actual
                    from industry_current i where batch=@batch and rehearsal=@demo
                    """,args);
                current["outstanding"]=await new StockRepository(db).OutstandingGrant(batch);
                current["records"]=JsonNode.Parse(await db.Scalar("""
                    select coalesce(json_agg(t),'[]')::text from (
                      select revision,step,action,state,actor,device,note,readings,created from process_records
                      where batch=@batch and (@before=0 or revision<@before) order by revision desc limit 30) t
                    """,args));
                result["current"]=current;
            }
        }
        await tx.CommitAsync(ct);
        return result;
    }

    static string Digest(Staff staff,object input)=>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {staff.Login,input})));

    static async Task<JsonObject?> Replay(Db db,Guid id,string signature,string factory)
    {
        if(!await db.Exists("select 1 from group_identity where site=@factory",new{factory}))throw AccessProfile.Denied();
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(@key,7800))",new{key=id.ToString()});
        var prior=await db.One("""
            select revision,action state,signature from process_versions where operation=@id
            union all select revision,state,signature from process_records where operation=@id
            union all select revision,action,signature from industry_versions where operation=@id
            union all select (evidence->>'revision')::integer,action,signature from industry_logs where operation=@id
            """,new{id});
        if(prior==null)return null;
        if(prior.Str("signature")!=signature)throw new Rule("操作号已被其他请求使用",409);
        prior.Remove("signature");
        return prior;
    }
}
