namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

sealed partial class ProcessDesk
{
    public async Task<object> MoveBulk(Staff staff,BulkRequest r,CancellationToken ct)
    {
        ProcessDesign.Check(r.Id,r.Factory,r.Note,r.Revision);
        var approval=r.Action is "批准报损" or "驳回报损" or "批准延期";
        var transfer=r.Action is "领用" or "退回";
        var bin=transfer || r.Action is "申请报损" or "分装";
        if(!ProcessRoute.Text(r.Source,100) || r.Action is not ("入库" or "领用" or "退回" or "分装" or
            "申请报损" or "批准报损" or "驳回报损" or "批准延期" or "料体完工") ||
            (transfer?!ProcessRoute.Text(r.Batch,100):r.Batch!="") ||
            (bin?!ProcessRoute.Text(r.Vessel,60):r.Vessel!="" || r.Kg!=0) ||
            (r.Action=="分装"?!ProcessRoute.Text(r.Destination,60):r.Destination!="") ||
            approval!=r.Request.HasValue || r.Request==Guid.Empty)
            throw new Rule("请核对料体、容器、领用批次和审批凭证");
        if(r.Action is "入库" or "批准延期")BulkStock.Duration(r.Minutes);
        else if(r.Minutes!=0)throw new Rule("此操作不能改变暂存期限");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn,ct);
        var scope=await Access(db,staff,true);
        if(!(approval?scope.Approve:r.Action=="料体完工"?scope.Review:scope.Stock))throw AccessProfile.Denied();

        // Downstream first, then the originating batch, matching the reporting and shipping gates.
        var key=new {demo,r.Source,r.Batch,r.Id};
        if(transfer && r.Batch!=r.Source)
            await db.Exec("select code from batches where code=@batch for no key update",key);
        await db.Exec("select code from batches where code=@source for no key update",key);
        var origin=await db.Get("""
            select i.*,b.wo,b.state status,p.stage->>'name' stage,p.state,
              coalesce((select max(revision) from bulk_moves where source=@source),0) seq
            from industry_current i join batches b on b.code=i.batch join process_current p using(batch)
            where i.batch=@source and i.rehearsal=@demo and i.industry='cosmetics'
              and not exists(select from bulk_uses where batch=i.batch and source<>i.batch)
            """,key);
        var line=origin.Int("line");
        scope.Check(line);
        var destLine=transfer?(await db.Get("select line from industry_current where batch=@batch and rehearsal=@demo",key)).Int("line"):line;
        scope.Check(destLine);
        var signature=Digest(staff,new {demo,bulk=r});
        if(!await db.Exists("select 1 from group_identity where site=@factory",new{r.Factory}))throw AccessProfile.Denied();
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(@token,8100))",new{token=r.Id.ToString()});
        if(await db.One("select revision,action state,signature from bulk_moves where operation=@id",key) is {} prior)
        {
            if(prior.Str("signature")!=signature)throw new Rule("操作号冲突",409);
            prior.Remove("signature");
            return prior;
        }
        if(origin.Num("seq")!=r.Revision || (r.Action=="入库")!=(r.Revision==0))
            throw new Rule("料体已变化，请刷新后再操作",409);
        var vessel=bin?r.Vessel.ToUpperInvariant():origin.Str("vessel");
        var dest=r.Destination.ToUpperInvariant();
        var kg=r.Kg;
        var revision=r.Revision+1;
        var atFill=origin.Str("status")=="生产中" && origin.Str("stage")=="灌装" && origin.Str("state")=="待开始";
        if(r.Action=="入库")
        {
            if(!atFill || origin.Str("bulk_phase")!="终审通过")throw new Rule("仅料体终审通过且尚未开始灌装时可入库",409);
            await BulkGate.Inputs(db,r.Source);
            await new ProductionRepository(db).RequireRunningLine(origin.Str("wo"));
            await BulkGate.Vessel(db,vessel,r.Source);
            kg=await db.Quantity("""
                with stored as (
                  insert into bulk_lots(source,kg,case_kg,made,expires)
                  select @source,m.kg,coalesce((b.rules->>'caseKg')::numeric,m.kg/(c.targets->>'units')::int),
                    t.made,t.made+@minutes*interval '1 minute'
                  from batches b join industry_logs c on c.batch=b.code and c.action='清场'
                  cross join lateral (select sum(net*kg) kg from batch_usage where batch=b.code and kind<>'包材') m
                  cross join lateral (select max(created) made from process_records where batch=b.code and action='完成') t
                  where b.code=@source and m.kg=(c.targets->>'kg')::numeric and m.kg>0
                  returning kg)
                select coalesce(sum(kg),0) from stored
                """,new{r.Source,r.Minutes});
            if(kg<=0)throw new Rule("净投料与配料目标不符",409);
            await db.Exec("insert into bulk_uses(batch,source) values(@source,@source)",key);
        }
        else
        {
            var w=await db.Get("""
                select w.*,w.deadline<=clock_timestamp() expired from bulk_windows w where w.source=@source
                """,key);
            kg=bin?kg:w.Num("kg");
            if(r.Action=="批准延期")
            {
                if(!w.Flag("expired") || w.Str("pending")!=r.Request.ToString() || w.Str("phase")!="终审通过"
                   || origin.Str("bulk_phase")!="终审通过")throw new Rule("延期须本次到期复检终审通过",409);
                if(await db.Exists("select 1 from lab_events where sample=@request and actor=@login",new {r.Request,staff.Login}))
                    throw new Rule("参与本次复检人员不得批准延期",403);
                await BulkGate.Inputs(db,r.Source);
            }
            else if(approval)
            {
                var loss=await db.Get("""
                    select kg,vessel,actor from bulk_moves m where operation=@request and source=@source
                    and action='申请报损' and not exists(select from bulk_moves where request=m.operation)
                    """,new{r.Source,r.Request});
                BulkStock.Independent(staff.Login,loss.Str("actor"));
                kg=loss.Num("kg");
                vessel=loss.Str("vessel");
            }
            else if(r.Action=="料体完工")
            {
                var repo=new StockRepository(db);
                if(!atFill || await repo.OutstandingGrant(r.Source) || await repo.RemainingStock(r.Source) ||
                    await db.Exists("select 1 from bulk_lines where batch=@source and remaining<>0",key))
                    throw new Rule("仅未灌装、无余料和未结授权的生产批可单独完工",409);
                await new ProductionRepository(db).RequireRunningLine(origin.Str("wo"));
                await db.Exec("update batches set state='料体完工',closed=now() where code=@source",key);
                await new ProductionRepository(db).CompleteOrder(origin.Str("wo"));
            }
            else
            {
                var binRow=await db.Get("select kg,held from bulk_bins where source=@source and vessel=@vessel",new{r.Source,vessel});
                var left=transfer?await db.Quantity("""
                    select coalesce(sum(remaining),0) from bulk_lines where source=@source and batch=@batch
                    """,key):0;
                var balance=new BulkStock(binRow.Num("kg"),binRow.Num("held"),left,w.Flag("expired"),origin.Str("bulk_phase")=="终审通过");
                balance.Move(r.Action,kg);
                if(r.Action is "分装" or "领用")await BulkGate.Inputs(db,r.Source);
                if(r.Action=="分装")
                {
                    if(dest==vessel || await db.Exists("select 1 from bulk_bins where source=@source and vessel=@dest",new{r.Source,dest}))
                        throw new Rule("分装须使用新的空容器",409);
                    await BulkGate.Vessel(db,dest,r.Source);
                }
                if(r.Action=="领用")await IssueBulk(db,r,staff,signature);
                if(r.Action=="退回")
                {
                    await BulkGate.Vessel(db,vessel,r.Source);
                    if(kg>await db.Quantity("""
                         select coalesce(sum(case when action='领用' then kg else -kg end),0)
                         from bulk_moves where source=@source and batch=@batch and vessel=@vessel
                         """,new {r.Source,r.Batch,vessel}))throw new Rule("余料须退回原领用容器，数量不能超过净领用",409);
                }
            }
        }
        scope.Check(line);
        scope.Check(destLine);
        if(r.Action is "分装" or "领用" && !await db.Exists("select 1 from bulk_windows where source=@source and deadline>clock_timestamp()",key))
            throw new Rule("料体暂存已到期",409);
        await db.Exec("""
            insert into bulk_moves(operation,source,revision,action,vessel,destination,batch,kg,request,until_at,actor,note,signature)
            values(@id,@source,@revision,@action,@vessel,nullif(@dest,''),nullif(@batch,''),@kg,@request,
                case when @action='批准延期' then clock_timestamp()+@minutes*interval '1 minute' end,@login,@note,@signature)
            """,new{r.Id,r.Source,revision,r.Action,vessel,dest,r.Batch,kg,r.Request,r.Minutes,staff.Login,r.Note,signature});
        await tx.CommitAsync(ct);
        return new{revision,state=r.Action};
    }

    static async Task IssueBulk(Db db,BulkRequest r,Staff staff,string signature)
    {
        var key=new {r.Source,r.Batch};
        var row=await db.Get("""
            select b.wo,p.position,p.state,p.revision,p.stage->>'name' step,u.source,
              (select ord::int from jsonb_array_elements(p.route->'steps') with ordinality x(s,ord) where s->>'name'='灌装') filling
            from industry_current i join batches b on b.code=i.batch join process_current p on p.batch=i.batch
            join industry_current a on a.batch=@source join batches s on s.code=@source
            left join bulk_uses u on u.batch=i.batch
            where b.code=@batch and b.state='生产中' and i.industry=a.industry and i.product=a.product and i.vessel is not null
              and sop_recipe(b.bom,b.rules)=sop_recipe(s.bom,s.rules) and b.unit_weights=s.unit_weights
              and (b.rules->'caseKg') is not distinct from (s.rules->'caseKg') and i.plan->>'bulk'=a.plan->>'bulk'
            """,key);
        await new ProductionRepository(db).RequireRunningLine(row.Str("wo"));
        await new QualityManagement(db).Gate("feed",r.Batch,"","");
        if(await new DispatchRepository(db).Quarantined(r.Batch))throw new Rule("目标批次已隔离",409);
        if(row["source"]!=null)
        {
            if(row.Str("source")!=r.Source || row.Str("state")=="已完成")
                throw new Rule("禁止混用料体批号或向已完成批次发料",409);
            return;
        }
        if(row.Num("revision")!=0 || await db.Exists("""
             select 1 from allocations where batch=@batch union all select 1 from active_inputs where batch=@batch
             """,key))throw new Rule("仅已清场、未开始加工且未领原料的同配方批次可继承料体",409);
        await db.Exec("insert into bulk_uses(batch,source) values(@batch,@source)",key);
        await db.Exec("""
            insert into process_records(operation,batch,revision,step,position,action,state,readings,actor,device,note,signature)
            values(@id,@batch,1,1,@position,'继承料体','待开始','[]',@login,'料体仓',@note,@signature)
            """,new{r.Id,r.Batch,position=row.Int("filling"),staff.Login,note="来源 "+r.Source+" · "+r.Note,signature});
    }
}
