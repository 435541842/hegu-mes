namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;

static class ProcessGate
{
    public static async Task Bind(Db db,string batch)
    {
        // Wait for a publishing transaction before taking a new read-committed snapshot.
        await db.Exec("""
            select pg_advisory_xact_lock_shared(780001,o.line) from batches b join orders o on o.code=b.wo
            where b.code=@batch
            """,new{batch});
        var live=await db.One("""
            select d.operation,d.recipe=sop_recipe(b.bom,b.rules) matches,d.route,d.retire,b.config
            from batches b join orders o on o.code=b.wo
            join process_versions d on d.line=o.line and d.product=b.product and d.action='发布'
            where b.code=@batch order by d.revision desc limit 1
            """,new{batch});
        if(live==null || live.Flag("retire"))return;
        if(!live.Flag("matches"))throw new Rule("工艺路线与配方已不匹配，请修订并复核路线",409);
        live["route"]!.Deserialize<ProcessRoute>(JsonSerializerOptions.Web)!
            .Validate(LinePolicy.Devices(live["config"]?["stations"]?.ToString()??"投料岗=D01|包装岗=D02"));
        await db.Exec("insert into process_bindings(batch,publication) values(@batch,@publication)",
            new{batch,publication=Guid.Parse(live.Str("operation"))});
    }

    public static async Task<IndustryProgress?> Check(Db db,string batch,string action,bool replay,string lot,decimal amount)
    {
        var stock=await BulkGate.Read(db,batch);
        var row=await db.Get("select c.position,case when c.stage->>'name'='灌装' then c.position else -1 end fill_step,c.state,c.stage->>'mode' mode,i.vessel,i.first_ok,i.bulk_phase,i.final_phase,i.industry from process_current c left join industry_current i on i.batch=c.batch where c.batch=@batch",new{batch});
        var inherited=stock!=null && stock.Str("source")!=batch;
        var packaging=row.Str("industry")=="cosmetics" && row.Str("state")=="待开始" && row.Num("position")==row.Num("fill_step");
        if((packaging || inherited) && action is "feed" or "issue" or "correct" or "remainder" or "undoFeed" or "reconcile")
        {
            if(!packaging || action is "undoFeed" or "reconcile" || !await db.Exists("""
                 select 1 from lots l join materials m on l.material=m.code where l.code=@lot and m.kind='包材'
                 """,new{lot}))throw new Rule("灌装前仅可投放或按批号调整包材",409);
        }
        if(stock!=null)
        {
            var balance=BulkGate.Balance(stock);
            if(action is "report" or "adjustReport")
            {
                if(row.Str("state")=="已完成")throw new Rule("料体已核清，禁止调整已完成工序的报工",409);
                if(action=="report")balance.Report(amount,stock.Num("case_kg"));
                else balance.RequireUsable();
                await BulkGate.Inputs(db,stock.Str("source"));
            }
            if(action is "ship" or "release" or "stock" or "wmsPick" or "wmsTask" or "close" or "split")
            {
                if(!balance.Passed || balance.Remaining!=0)throw new Rule("来源料体异常或本批仍有余量",409);
                await BulkGate.Inputs(db,stock.Str("source"));
            }
        }
        if(!packaging || action is not ("feed" or "correct"))
            new ProcessProgress(row.Int("position"),row.Str("state")).Guard(action,row.Str("mode"),replay);
        if(row["industry"]==null)return null;
        var progress=IndustryGate.Progress(row);
        progress.Guard(action,packaging || row.Str("mode")=="投料" && row.Str("state") is not ("待开始" or "已完成"));
        return progress;
    }
}
