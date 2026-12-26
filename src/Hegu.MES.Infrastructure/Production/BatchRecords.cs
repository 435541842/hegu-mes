namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using IsolationLevel=System.Data.IsolationLevel;

sealed class BatchRecords(NpgsqlDataSource source,bool demo)
{
    sealed record Scope(Staff Staff,AccessProfile? Profile)
    {
        public bool Can(string action)
        {
            try
            {
                if(Profile==null)Permissions.Authorize(Staff.Role,action);
                else Profile.Authorize(action,DateTimeOffset.UtcNow);
                return true;
            }
            catch(Rule){return false;}
        }

        public async Task Check(Db db,string batch)
        {
            if(string.IsNullOrWhiteSpace(batch) || batch.Length>100 ||
               !await db.Exists("""
                    select 1 from batches b join orders o on o.code=b.wo
                    where b.code=@batch and (@all or o.line=any(@lines))
                    """,new {batch,all=Profile==null,lines=Profile?.Lines??[]}))
                throw AccessProfile.Denied();
        }
    }

    async Task<Scope> Access(Db db,Staff staff,bool write)
    {
        if(!await staff.Valid(db,demo,write))throw AccessProfile.Denied();
        var profile=staff.Role=="custom"?await ScopedAccess.Load(db,staff):null;
        if(!WorkspaceMenu.Visible("ebr",staff.Role,profile,DateTimeOffset.UtcNow))throw AccessProfile.Denied();
        return new(staff,profile);
    }

    const string Summary="""
        select encode(sha256(convert_to(string_agg(ebr_digest(section,page,content),'' order by section collate "C",page),'UTF8')),'hex') digest,
          (select jsonb_object_agg(section,n) from
            (select section,sum(jsonb_array_length(content)) n from pages group by section) t) counts
        from pages
        """;

    static Task<JsonObject> Live(Db db,string batch)=>db.Get("""
        with pages as materialized (select * from ebr_blocks(@batch))
        select x.*,ebr_gaps(@batch) gaps from (
        """+Summary+") x",new {batch});

    static async Task<JsonObject> Snapshot(Db db,string batch,int version)
    {
        var summary=await db.Get("""
            with pages as materialized (select section,page,content from ebr_pages where batch=@batch and version=@version)
            select s.*,x.counts,x.digest=s.digest intact,
            (select jsonb_agg(jsonb_build_object('step',step,'actor',actor,'note',note,'state',state,'time',created,'id',operation)
              order by step) from ebr_reviews where batch=@batch and version=@version) reviews
            from ebr_status s cross join (
            """+Summary+") x where s.batch=@batch and s.version=@version",new {batch,version});
        if(!summary.Flag("intact"))throw new Rule("批记录摘要校验失败，请联系管理员",409);
        return summary;
    }

    public async Task<object> Read(Staff user,string batch,int version,string section,int page,string q,
        string before,int line,string phase,CancellationToken ct)
    {
        if(version<0 || page<0 || line<0 || before.Length>100 || q.Length>100 || section.Length>40 || phase.Length>20)
            throw new Rule("请核对电子批记录查询条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        var scope=await Access(db,user,false);
        var permissions=new {observe=scope.Can("ebrObserve"),submit=scope.Can("ebrSubmit"),review=scope.Can("ebrReview"),
            archive=scope.Can("ebrArchive"),export=scope.Can("ebrExport")};
        if(batch=="")
            return await db.Get("""
                with area as (select id,name from lines where @all or id=any(@lines)), matches as (
                  select b.code,b.wo,b.product,m.name,b.started,b.closed,b.qty,b.state,b.released,o.line,
                    coalesce(s.state,'未提交') phase,coalesce(s.version,0) version,s.author,s.updated
                  from batches b join orders o on o.code=b.wo join area l on l.id=o.line join products m on m.code=b.product
                  left join lateral(select * from ebr_status where batch=b.code order by version desc limit 1) s on true
                  where (@line=0 or o.line=@line) and (@before='' or b.code<@before)
                    and (@phase='' or @phase=coalesce(s.state,'未提交'))
                    and (@q='' or strpos(lower(concat_ws(' ',b.code,b.wo,b.product,m.name)),lower(@q))>0
                      or exists(select 1 from events e where e.batch=b.code and e.lot=@q)
                      or exists(select 1 from industry_batches i where i.batch=b.code and i.bulk=@q)
                      or exists(select 1 from bulk_uses u join industry_batches a on a.batch=u.source
                          where u.batch=b.code and (a.bulk=@q or u.source=@q or exists(select from bulk_moves m
                            where m.source=u.source and (m.vessel=upper(@q) or m.destination=upper(@q)))))
                      or exists(select 1 from industry_logs l left join lab_samples s on s.operation=l.sample
                           where l.batch=b.code and (l.vessel=upper(@q) or s.code=@q))
                      or exists(select 1 from input_tree(b.code) i where i.lot=@q)
                      or exists(select 1 from shipments h where h.batch=b.code and h.slip=@q))
                  order by b.code desc limit 21
                )
                select coalesce((select json_agg(x order by code desc) from matches x),'[]') items,
                    coalesce((select json_agg(l order by id) from area l),'[]') lines
                """,new {all=scope.Profile==null,lines=scope.Profile?.Lines??[],line,q=q.Trim(),phase,before});
        await scope.Check(db,batch);
        var args=new {batch,version,section,page};
        if(section!="")
        {
            // Page the indexed event keys before projecting JSON. All snapshots have the same order.
            var query=version>0?
                "select content::text from ebr_pages where batch=@batch and version=@version and section=@section and page=@page":
                section=="操作流水"?"""
                    select jsonb_agg(jsonb_strip_nulls(ebr_event(e)) order by k.at,k.id)::text from
                    (select at,id from events where batch=@batch order by at,id limit 100 offset @page::bigint*100) k
                    join events e using(id)
                    """:"""
                    select jsonb_agg(jsonb_strip_nulls(x.item) order by x.ts,x.ref,x.item)::text from
                    (select ts,ref,item from ebr_facts(@batch) where section=@section order by ts,ref,item limit 100 offset @page::bigint*100) x
                    """;
            var content=await db.Scalar(query,args);
            return new {rows=JsonNode.Parse(content==""?"[]":content)};
        }
        var info=await db.Get("""
            select b.code,b.wo,b.product,m.name,b.qty,b.state,b.started,b.closed,b.released,b.shipped,o.line,
              coalesce((select jsonb_agg(s order by version desc) from ebr_status s where batch=b.code),'[]') versions
            from batches b join orders o on o.code=b.wo join products m on m.code=b.product where b.code=@batch
            """,args);
        var live=await Live(db,batch);
        return new {info,live,permissions,snapshot=version==0?null:await Snapshot(db,batch,version)};
    }

    static async Task<BatchReview> Latest(Db db,string batch)
    {
        var row=await db.One("select * from ebr_status where batch=@batch order by version desc limit 1",new {batch});
        return row==null?new(0,0,"未提交","","",""):
            new(row.Int("version"),row.Int("step"),row.Str("state"),row.Str("author"),row.Str("reviewer"),row.Str("digest"));
    }

    static async Task Observe(Db db,EbrCommand r,string actor,string signature)
    {
        BatchReview.Observation(r.Point,r.Temperature,r.Humidity);
        if(await db.Exec("""
            insert into ebr_environment(operation,batch,observed,point,temperature,humidity,actor,note,signature)
            select @id,code,coalesce(@observed::timestamptz,now()),@point,@temperature,@humidity,@actor,@note,@signature
            from batches where code=@batch and coalesce(@observed::timestamptz,now()) between started and least(closed,now())
            """,new {r.Id,r.Batch,observed=r.Observed?.ToUniversalTime(),point=r.Point.Trim(),r.Temperature,r.Humidity,
                actor,note=r.Note.Trim(),signature})!=1)throw new Rule("实测时间须在本批开工至结批之间且不能晚于当前时间");
    }
    public async Task<object> Apply(Staff staff,EbrCommand r,CancellationToken ct)
    {
        if(r.Id==Guid.Empty || r.Version<0 || r.Step<0 || string.IsNullOrWhiteSpace(r.Batch) ||
           r.Batch.Length>100 || string.IsNullOrWhiteSpace(r.Note) || r.Note.Length>300)
            throw new Rule("请核对批号和操作说明，最多 300 字");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        try
        {
            if(!await db.Exists("select 1 where pg_try_advisory_xact_lock(hashtextextended(@batch,590))",new {r.Batch}))
                throw new Rule("该批记录正在更新，请刷新后重试",409);
            var scope=await Access(db,staff,true);
            await scope.Check(db,r.Batch);
            var actor=staff.Login;
            var signature=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(r)));
            var prior=await db.One("""
                select actor,signature,version,state from ebr_reviews where operation=@id
                union all select actor,signature,0,'已登记' from ebr_environment where operation=@id
                """,new {r.Id});
            if(prior!=null)
            {
                if(prior.Str("actor")!=actor || prior.Str("signature")!=signature)throw new Rule("操作号冲突",409);
                return new {version=(int)prior.Num("version"),state=prior.Str("state")};
            }
            var last=await Latest(db,r.Batch);
            var permission=r.Action switch {
                "observe"=>"ebrObserve","submit"=>"ebrSubmit","review"=>"ebrReview","archive"=>"ebrArchive",
                "reject"=>last.State=="待质审"?"ebrReview":"ebrArchive",_=>throw new Rule("无效的批记录操作")
            };
            if(!scope.Can(permission))throw AccessProfile.Denied();
            if(last.Version!=r.Version || last.Step!=r.Step)throw new Rule("记录已更新，请刷新",409);
            var version=0;
            string state;
            if(r.Action=="observe")
            {
                if(last.State is "待质审" or "待终审")throw new Rule("审批期间请先退回再补录",409);
                await Observe(db,r,actor,signature);
                state="已登记";
            }
            else
            {
                var submit=r.Action=="submit";
                var live=await Live(db,r.Batch);
                var digest=live.Str("digest");
                if(r.Digest!=(submit?digest:last.Digest))throw new Rule("所见记录已变化，请刷新核对",409);
                state=last.Advance(r.Action,actor,digest,live["gaps"]!.AsArray().Count==0);
                version=submit?last.Version+1:last.Version;
                if(submit)
                {
                    await db.Exec("""
                        insert into ebr_versions(batch,version,digest) values(@batch,@version,@digest);
                        insert into ebr_pages(batch,version,section,page,content)
                        select @batch,@version,section,page,content from ebr_blocks(@batch);
                        """,new {r.Batch,version,digest});
                }
                else if(r.Action!="reject")await Snapshot(db,r.Batch,version);
                await db.Exec("""
                    insert into ebr_reviews(operation,batch,version,step,state,actor,note,signature)
                    values(@id,@batch,@version,@step,@state,@actor,@note,@signature)
                    """,new {r.Id,r.Batch,version,step=submit?1:last.Step+1,state,actor,note=r.Note.Trim(),signature});
                if(submit)await Snapshot(db,r.Batch,version);
            }
            if(!scope.Can(permission))throw AccessProfile.Denied();
            await db.Exec("select pg_notify('hegu_change',current_schema())");
            await tx.CommitAsync(ct);
            return new {version,state};
        }
        catch(PostgresException ex) when(ex.SqlState is "23505" or "40001")
        {
            throw new Rule("记录已变或同一测点时间重复，请刷新核对",409);
        }
    }

    public async Task<JsonObject> Export(Staff user,EbrExport r,bool apply,CancellationToken ct)
    {
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        var scope=await Access(db,user,true);
        if(!scope.Can("ebrExport"))throw AccessProfile.Denied();
        await scope.Check(db,r.Batch);
        var record=await Snapshot(db,r.Batch,r.Version);
        if(record.Str("state")!="已归档")throw new Rule("只能导出终审归档版本",409);
        var permit=await ExportGuard.Check(db,user,$"电子批记录 {r.Batch} V{r.Version}",record.ToJsonString(),apply);
        if(permit["watermark"]!=null)permit["snapshot"]=record;
        await tx.CommitAsync(ct);
        return permit;
    }
}
