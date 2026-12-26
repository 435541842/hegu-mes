namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

static class BulkGate
{
    // Callers already hold the destination batch lock. A fresh statement after the source
    // lock sees any inspection committed by the transaction that held it.
    public static async Task<JsonObject?> Read(Db db,string batch)
    {
        var source=await db.Scalar("select source from bulk_uses where batch=@batch",new {batch});
        if(source=="")return null;
        if(source!=batch)await db.Exec("select code from batches where code=@source for share",new {source});
        return await db.Get("""
            select l.*,w.case_kg,w.deadline<=clock_timestamp() expired,i.bulk_phase='终审通过' passed,
              exists(select from recalls where batch=l.source and status<>'已排除') recalled
            from bulk_lines l join bulk_windows w using(source) join industry_current i on i.batch=l.source
            where l.batch=@batch
            """,new {batch});
    }

    public static BulkStock Balance(JsonObject row)=>new(0,0,row.Num("remaining"),row.Flag("expired"),
        row.Flag("passed") && !row.Flag("recalled"));

    public static async Task Inputs(Db db,string batch)
    {
        var dispatch=new DispatchRepository(db);
        await dispatch.LockInputs(batch);
        foreach(var lot in await dispatch.InputBalances(batch))lot.EnsureCleared();
        if(await dispatch.Quarantined(batch))throw new Rule("来源批次已隔离或召回",409);
        await new QualityManagement(db).Gate("feed",batch,"","");
    }

    public static async Task Step(Db db,string batch,string action,bool filling,bool finishing)
    {
        if(!filling)return;
        var row=await Read(db,batch);
        if(row==null)
        {
            if(action=="开始" && await db.Exists("select 1 from industry_current where batch=@batch and industry='cosmetics' and missing_net_input(@batch)",new{batch}))
                throw new Rule("灌装前请补齐必需包材",409);
            return;
        }
        if(action=="开始")
        {
            Balance(row).RequireUsable();
            if(row.Num("issued")<=0 || await new ProductionRepository(db).MissingIngredient(batch))
                throw new Rule("先领用合格料体并补齐包材",409);
            await Inputs(db,row.Str("source"));
        }
        if(finishing && row.Num("remaining")!=0)
            throw new Rule("本批仍有线边余料，请退回容器后再完成工序",409);
    }

    public static async Task Vessel(Db db,string vessel,string source)
    {
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(@vessel,8000))",new {vessel});
        if(await db.Exists("""
            select 1 from industry_logs c join batches b on b.code=c.batch
             where c.vessel=@vessel and b.code<>@source and b.state='生产中'
            union all select 1 from bulk_bins b where b.vessel=@vessel and b.source<>@source
                and (b.kg>0 or exists(select from bulk_lines l where l.source=b.source and l.remaining>0))
            """,new {vessel,source}))throw new Rule("容器已占用或仍有待退回余料",409);
    }
}
