namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
sealed class ProductionRepository(Db db) : IProductionRepository
{
    public Task<IndustryProgress?> CheckRoute(string batch,string action,bool replay,string lot,decimal amount)=>ProcessGate.Check(db,batch,action,replay,lot,amount);
    public async Task BindInstructions(string batch)
    {
        await ProcessGate.Bind(db,batch);
        await IndustryGate.Bind(db,batch);
        var args=new {batch};
        await db.Exec("""
            select pg_advisory_xact_lock_shared(580001,o.line)
            from batches b join orders o on o.code=b.wo where b.code=@batch
            """,args);
        if(await db.Exists("""
            select 1 from batches b join orders o on o.code=b.wo
            join sop_published d on d.line=o.line and d.product=b.product and not d.withdraw
            where b.code=@batch and (d.recipe<>sop_recipe(b.bom,b.rules)
               or not exists(select 1 from andon_stations s where s.line=d.line and s.station=d.station))
            """,args))throw new Rule("生效指导书与配方或工位不匹配，请先完成修订审批",409);
        await db.Exec("""
            insert into sop_bindings(batch,device,doc)
            select b.code,s.device,d.id from batches b join orders o on o.code=b.wo
            join sop_published d on d.line=o.line and d.product=b.product and not d.withdraw
            join andon_stations s on s.line=d.line and s.station=d.station where b.code=@batch
            """,args);
    }

    public async Task CheckInstructions(string batch,string device,string action,Staff staff)
    {
        var args=new {batch,device,action,staff.Login,stamp=staff.Version};
        var gate=await db.Get("""
            select count(*) n,coalesce(bool_and(r.state is not distinct from '完成'),false) done,
              count(*) filter(where d.qualification and k.evidence is null) missing,
              min(k.expires) deadline
            from sop_bindings b join sop_docs d on d.id=b.doc
            left join sop_runs r on r.doc=b.doc and r.batch=b.batch and r.device=b.device and r.subject=@login and r.stamp=@stamp
            left join lateral sop_skill(@login,d.line,d.station) k on d.qualification
            where b.batch=@batch and b.device=@device and (@action='reserve' or
              d.process=case when @action='feed' then '投料' else '报工' end)
            """,args);
        if(gate.Num("n")==0)return;
        DateTimeOffset? until=null;
        if(staff.Role=="custom")
            until=(await ScopedAccess.Load(db,staff)).Authorize("sopSign",DateTimeOffset.UtcNow).Until;
        if(gate.Num("missing")!=0)throw new Rule("作业岗位资格无效，请联系主管核实",403);
        if(!gate.Flag("done"))throw new Rule("请先完成本批次本设备的作业指导书签收、步骤和首件复核",409);
        if(action=="reserve")
            await db.Exec("""
                select set_config('mes.access_until',coalesce(least(nullif(current_setting('mes.access_until',true),'')::timestamptz,
                    @until::timestamptz,nullif(@expiry,'')::timestamptz)::text,''),true)
                """,new {until,expiry=gate.Str("deadline")});
    }

    public async Task RequireRunningLine(string wo)
    {
        // Use a separate statement after waiting, so READ COMMITTED sees the
        // stop that just committed. The order, not the request, identifies the line.
        var line=(await LockLine(wo)).Int("id");
        await PilotRun.Require(db,line);
        if (await db.Exists("select 1 from line_cases where line=@line and resumed is null",new {line}))
            throw new Rule("产线已停线，复产审批通过前禁止生产",409);
    }
    public Task<JsonObject> LockBatch(string batch, bool concurrentFeed = false) =>
        // Feed never mutates the batch. Concurrent scans may share the batch gate,
        // but each still exclusively locks its allocation. All other writers conflict.
        db.Get("select b.*,exists(select 1 from process_bindings k where k.batch=b.code) routed from batches b where b.code=@batch" +
            (concurrentFeed ? " for share" : " for no key update"), new { batch });
    public Task<JsonObject> LockLine(string wo) =>
        db.Get("select l.id from orders o join lines l on l.id=o.line where o.code=@wo for share of l", new { wo });
    public Task<int> CreateOrder(string wo, string product, int line, int plan) =>
        db.Exec("""
                    insert into orders(code,line,product,plan) select @wo,@line,code,@plan from products where code=@product
                    """, new { wo, product, line, plan });
    public Task<JsonObject> LockPlannedOrder(string wo) =>
        db.Get("select o.*,p.bom,p.rules,l.config from orders o join products p on o.product=p.code join lines l on o.line=l.id where o.code=@wo for update of o", new { wo });
    public Task<bool> IsLineBusy(int line) =>
        db.Exists("select 1 from orders where line=@line and state='生产中'", new { line });
    public Task<int> StartOrder(string wo) =>
        db.Exec("update orders set state='生产中' where code=@wo", new { wo });
    public Task<int> StartBatch(string batch, string wo) =>
        db.Exec("insert into batches(code,wo,version,bom,rules,config) select @batch,@wo,version,bom,rules,config from orders o join products p on p.code=o.product join lines l on l.id=o.line where o.code=@wo", new { batch, wo });
    public Task<JsonObject> FindBatch(string batch) =>
        db.Get("select * from batches where code=@batch", new { batch });
    public Task<decimal> CountReported(string batch) =>
        db.Quantity("select coalesce(sum(qty),0) from reports where batch=@batch and not voided", new { batch });
    public Task<int> AddReport(ProductionReport report) =>
        db.Exec("insert into reports(id,batch,qty,confirmed,device,scrap_kg,loose_kg,occurred_at) values(@id,@batch,@n,@confirmed,@device,@scrap,@loose,coalesce(@occurred::timestamptz,now()))", new { id = report.Id, batch = report.Batch, n = report.Units, confirmed = report.Confirmed, device = report.Device, scrap = report.Scrap, loose = report.Loose, occurred = report.Occurred });
    public Task<int> IncreaseYield(string batch, int n) =>
        db.Exec("update batches set qty=qty+@n where code=@batch", new { batch, n });

    public async Task<ReportEntry?> LockReport(string batch, string id)
    {
        var r = await db.One("""
            select qty,device,confirmed,revision from reports
            where batch=@batch and id=@id and not voided for update
            """, new { batch, id });
        return r == null ? null : new ReportEntry(id, r.Str("device"), r.Int("qty"), r.Flag("confirmed"), r.Int("revision"));
    }

    public Task<int> ConfirmReport(string batch, ReportEntry report) =>
        db.Exec("""
            update reports set confirmed=true,revision=revision+1
            where id=@id and batch=@batch and not confirmed and not voided and revision=@revision
            """, new { batch, report.Id, report.Revision });

    public async Task<int> CorrectReport(string batch, ReportChange change)
    {
        if(await BulkGate.Read(db,batch) is {} stock)BulkGate.Balance(stock).Report(change.Delta,stock.Num("case_kg"));
        return await db.Exec("""
            update reports set qty=case when @cancel then qty else @units end,voided=@cancel,revision=revision+1
            where id=@id and batch=@batch and revision=@revision and not voided
            """, new { batch, change.Original.Id, change.Original.Revision, change.Units, cancel = change.Void });

    }
    public Task<int> CorrectLabels(string batch, ReportChange change) =>
        db.Exec("""
            update printjobs set qty=case when @cancel then qty else @units end,
              state=case when @cancel then '已取消' else state end, revision=revision+1
            where id=@id and batch=@batch and state in ('待打印','待恢复','待发送') and opened_at is null and actual=0
            """, new { batch, change.Original.Id, change.Units, cancel = change.Void });

    public Task<bool> AwaitingConfirmation(string batch) =>
        db.Exists("select 1 from reports where batch=@batch and not confirmed and not voided", new { batch });
    public Task<bool> MissingIngredient(string batch) =>
        db.Exists("select 1 where missing_net_input(@batch)", new { batch });
    public Task<int> CloseBatch(string batch) =>
        db.Exec("update batches set state='已结批',closed=now() where code=@batch", new { batch });
    public Task<JsonObject> LockOrder(string wo) =>
        db.Get("select * from orders where code=@wo for update", new { wo });
    public Task<string> TotalProduced(string wo) =>
        db.Scalar("select sum(qty) from batches where wo=@wo", new { wo });
    public Task<int> CompleteOrder(string wo) =>
        db.Exec("update orders set state='已完工' where code=@wo", new { wo });
    public Task<int> ClosePartialOrder(string wo, int remaining) =>
        db.Exec("update orders set plan=plan-@remaining,state='已完工' where code=@wo", new { wo, remaining });
    public Task<int> StartChildOrder(string next, string prod, int remaining, string wo) =>
        db.Exec("insert into orders(code,line,product,plan,state,parent,day) select @next,line,@prod,@remaining,'生产中',code,day from orders where code=@wo", new { next, prod, remaining, wo });
    public Task<int> ChangeVersion(string wo, string prod) =>
        db.Exec("update orders set version=version+1,product=@prod where code=@wo", new { wo, prod });
    public Task<int> StartNextBatch(string cp, string next,string previous) =>
        db.Exec("""
                        insert into batches(code,wo,version,bom,rules,config)
                        select @cp,@next,o.version,coalesce(b.bom,p.bom),coalesce(b.rules,p.rules),l.config
                        from orders o join products p on p.code=o.product
                        left join batches b on b.code=@previous and b.wo=o.code and b.product=o.product
                        join lines l on o.line=l.id where o.code=@next
                        """, new { cp, next, previous });
    public Task<JsonObject> FindNextBatch(string cp) =>
        db.Get("select * from batches where code=@cp", new { cp });
}
