namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;
using Isolation = System.Data.IsolationLevel;

sealed partial class DeskService
{
    internal static string Audience(Staff user,AccessProfile? access)
    {
        var now=DateTimeOffset.UtcNow;
        return JsonSerializer.Serialize(new { user.Role,user.Version,
            kinds=DeskPolicy.Kinds.Where(k=>WorkspaceMenu.Visible(k,user.Role,access,now)),
            lines=access?.Lines.Order(),zones=access?.Zones.Order(StringComparer.Ordinal) });
    }

    static void Check(Scope scope,ReportDesign design)
    {
        if(design?.Query==null || !DeskPolicy.Kinds.Contains(design.Query.Kind) || design.Query.Page!=0)
            throw new Rule("请选择单一数据源，统计覆盖全部匹配记录");
        scope.Check(design.Query);
        AnalyticsPolicy.Validate(design.Name,design.Rows,design.Columns,design.Metric,
            design.Chart,design.Frequency,design.Hour);
    }

    static string Axis(string key)=>key switch {
        ""=>"''::text","day"=>"day::text","month"=>"to_char(day,'YYYY-MM')",
        "name"=>"name","place"=>"place","status"=>"status","unit"=>"unit",
        _=>throw new Rule("无效的统计维度")
    };

    static async Task<JsonObject> Aggregate(Db db,Scope scope,ReportDesign design)
    {
        Check(scope,design);
        var q=design.Query;
        var metric=design.Metric switch {
            "sum"=>"sum(qty)","avg"=>"avg(qty)","min"=>"min(qty)","max"=>"max(qty)",
            "count"=>"count(*)",_=>throw new Rule("无效指标")
        };
        // Quantities of different units must never be added together.
        var unit=design.Metric=="count"?"'笔'::text":"unit";
        var sql=$"""
            with entries as ({Source(q.Kind)}), cells as (
              select {Axis(design.Rows)} as label,{Axis(design.Columns)} as series,
                 {unit} as measure,count(*) as n,{metric} as value
              from entries {Filters} group by 1,2,3 order by 1,2,3 limit 501
            )
            select now() as generated,coalesce(json_agg(cells order by label,series,measure),'[]') as cells from cells
            """;
        var result=await db.Get(sql,new{full=scope.Access==null, lines=scope.Access?.Lines??[],zones=scope.Access?.Zones??AllZones,
            query=q.Q.Trim(),q.Status,line=q.Line??0,q.Zone,start=q.From,endday=q.To,q.Min,q.Max});
        if(result["cells"]!.AsArray().Count>500)throw new Rule("超过 500 个统计单元，请缩小筛选范围或改用月度等维度");
        result["design"]=JsonSerializer.SerializeToNode(design,Wire);
        return result;
    }

    static bool CanExport(Scope scope)
    {
        if(scope.Access==null)return GovernancePolicy.FixedExporter(scope.User.Role);
        try { scope.Access.Authorize("exportTask",scope.Now); return true; }
        catch(Rule) { return false; }
    }

    public async Task<JsonObject> Preview(Staff user,ReportDesign design,CancellationToken ct,bool export,bool apply)
    {
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(Isolation.RepeatableRead,ct);
        var db=new Db(conn, ct);
        var scope=await Authorize(db,user,false);
        if(export && !CanExport(scope))throw AccessProfile.Denied();
        var result=await Aggregate(db,scope,design);
        if(!export)return result;
        return await Export(db,tx,user,result,"实时报表",apply);
    }

    public async Task<JsonObject> Catalog(Staff user,CancellationToken ct)
    {
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(Isolation.RepeatableRead,ct);
        var db=new Db(conn, ct);
        var scope=await Authorize(db,user,false);
        return await db.Get("""
            select @canexport as "canExport",coalesce((select json_agg(d order by updated desc) from (
                select id,revision,design,due,issue,updated from report_designs
                where login=@login and simulated=@sim and design->'query'->>'kind'=any(@kinds)
                and (@full or (coalesce(design->'query'->>'zone','')='' or design->'query'->>'zone'=any(@zones))
                  and (design->'query'->>'line' is null or (design->'query'->>'line')::int=any(@lines)))
            ) d),'[]') designs,coalesce((select json_agg(r order by sent desc) from (
                select s.id,s.sent,s.snapshot->'design'->>'name' as name from report_deliveries s
                join report_designs d on d.id=s.report where login=@login and simulated=@sim and audience=@audience
                and s.sent>=now()-interval '30 days' order by s.sent desc limit 100
            ) r),'[]') deliveries
            """,new{user.Login,sim=user.IsDemo,canexport=CanExport(scope),kinds=DeskPolicy.Kinds.Where(scope.Can).ToArray(),
                full=scope.Access==null,lines=scope.Access?.Lines??[],zones=scope.Access?.Zones??AllZones,
                audience=Audience(user,scope.Access)});
    }

    public async Task<JsonObject> OpenDelivery(Staff user,Guid id,CancellationToken ct,bool export,bool apply)
    {
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(Isolation.RepeatableRead,ct);
        var db=new Db(conn, ct);
        var scope=await Authorize(db,user,false);
        if(export && !CanExport(scope))throw AccessProfile.Denied();
        var json=await db.Scalar("""
            select s.snapshot::text from report_deliveries s join report_designs d on d.id=s.report
            where s.id=@id and login=@login and simulated=@sim and audience=@audience
              and s.sent>=now()-interval '30 days'
            """,new{id,user.Login,sim=user.IsDemo,audience=Audience(user,scope.Access)});
        if(json=="")throw AccessProfile.Denied();
        var result=JsonNode.Parse(json)!.AsObject();
        Check(scope,result["design"]!.Deserialize<ReportDesign>(Wire)!);
        if(export)return await Export(db,tx,user,result,"订阅报表 "+id,apply);
        return result;
    }

    static async Task<JsonObject> Export(Db db,NpgsqlTransaction tx,Staff user,JsonObject result,string kind,bool apply)
    {
        var design=result["design"]!.AsObject();
        var q=design["query"]!.AsObject();
        var label=q.Str("kind") switch {"orders"=>"生产工单","qc"=>"批次","stock"=>"库存",_=>"采购"};
        var title=$"{kind} · {design.Str("name")} · {label} · {result["cells"]!.AsArray().Count} 个统计单元";
        var permit=await ExportGuard.Check(db,user,title,design.ToJsonString()+result["cells"]!.ToJsonString(),apply);
        await tx.CommitAsync();
        if(permit.ContainsKey("approval"))return permit;
        result["watermark"]=permit.Str("watermark");
        return result;
    }

    public async Task<object> ChangeReport(Staff user,ReportEdit input,CancellationToken ct)
    {
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn, ct);
        var scope=await Authorize(db,user,true);
        await Governance.Actor(db,user);
        if(input.Id==null ? input.Revision!=0 || input.Delete : input.Revision<1)throw new Rule("报表版本无效");
        var identity=new{user.Login,sim=user.IsDemo,input.Id,input.Revision};
        if(input.Delete)
        {
            if(await db.Exec("delete from report_designs where id=@id and login=@login and simulated=@sim and revision=@revision",identity)!=1)
                throw new Rule("报表已变化，请刷新",409);
            await tx.CommitAsync(ct);
            return new {deleted=true};
        }
        var design=input.Design??throw new Rule("请填写报表设计");
        Check(scope,design);
        if(input.Id==null)
        {
            await db.Exec("select pg_advisory_xact_lock(hashtextextended(current_schema()||'.analytics.'||@login,0))",identity);
            if(await db.Exists("select 1 from report_designs where login=@login and simulated=@sim offset 19",identity))
                throw new Rule("每个账号最多保存 20 张报表");
        }
        var args=new{user.Login,sim=user.IsDemo,user.Role,user.Version,input.Id,input.Revision,
            design=JsonSerializer.Serialize(design,Wire),due=AnalyticsPolicy.Next(design.Frequency,design.Hour,scope.Now)};
        try
        {
            // Db.Get wraps in a subquery. Use Scalar for top-level modifying CTEs.
            var json=await db.Scalar(input.Id==null?"""
                insert into report_designs(login,simulated,role_key,actor_version,design,due)
                values(@login,@sim,@role,@version,@design::jsonb,@due)
                returning json_build_object('id',id,'revision',revision,'due',due)::text
                """:"""
                update report_designs set design=@design::jsonb,due=@due,role_key=@role,actor_version=@version,
                  issue='',updated=now(),revision=revision+1 where login=@login and simulated=@sim and id=@id and revision=@revision
                  returning json_build_object('id',id,'revision',revision,'due',due)::text
                """,args);
            if(json=="")throw new Rule("报表已变化，请刷新",409);
            await tx.CommitAsync(ct);
            return JsonNode.Parse(json)!;
        }
        catch(PostgresException ex) when(ex.SqlState=="23505"){throw new Rule("已有同名报表，请更换名称",409);}
    }

    internal static async Task<string> AutomatedReport(Db db,Staff user,FlowStep step)
    {
        var item=await db.One("""
            select design from report_designs where id=@report and revision=@revision and login=@login
              and simulated=@sim and actor_version=@version and role_key='admin' for share
            """,new{step.Report,step.Revision,user.Login,sim=user.IsDemo,user.Version})
            ??throw new Rule("报表已删除或版本、权限已变化");
        var design=item["design"]!.Deserialize<ReportDesign>(Wire)!;
        var result=await Aggregate(db,new Scope(user,null,DateTimeOffset.UtcNow),design);
        return await db.Scalar("""
            insert into report_deliveries(report,scheduled,audience,snapshot)
            values(@report,clock_timestamp(),@audience,@snapshot::jsonb) returning id
            """,new{step.Report,audience=Audience(user,null),snapshot=result.ToJsonString()});
    }

    public async Task<bool> Deliver(CancellationToken ct)
    {
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(Isolation.RepeatableRead,ct);
        var db=new Db(conn, ct);
        var row=await db.One("""
            select * from report_designs where due<=now() and (not simulated or @demo)
            order by due,id limit 1 for update skip locked
            """,new{demo});
        if(row==null)return false;
        var id=Guid.Parse(row.Need("id"));
        var user=new Staff(row.Need("login"),row.Need("role_key"),"",row.Need("actor_version"),false);
        var design=row["design"]!.Deserialize<ReportDesign>(Wire)!;
        var scheduled=row["due"]!.GetValue<DateTimeOffset>().ToUniversalTime();
        try
        {
            if(!await user.ValidAccount(db,demo,true))throw AccessProfile.Denied();
            var access=user.Role=="custom"?await ScopedAccess.Load(db,user):null;
            var scope=new Scope(user,access,DateTimeOffset.UtcNow);
            var (from,to)=AnalyticsPolicy.Period(design.Frequency,scheduled);
            var audience=Audience(user,access);
            var result=await Aggregate(db,scope,design with {Query=design.Query with {From=from,To=to}});
            if(audience!=Audience(user,access))throw AccessProfile.Denied();
            await db.Exec("""
                insert into report_deliveries(report,scheduled,audience,snapshot)
                values(@id,@scheduled,@audience,@snapshot::jsonb) on conflict do nothing
                """,new{id,scheduled,audience,snapshot=result.ToJsonString()});
            var next=AnalyticsPolicy.Next(design.Frequency,design.Hour,scheduled);
            await db.Exec("update report_designs set due=@next where id=@id",new{id,next});
        }
        catch(Rule failure)
        {
            await db.Exec("update report_designs set due=null,issue=@issue where id=@id",new{id,issue=failure.Message});
        }
        await tx.CommitAsync(ct);
        return true;
    }
}
