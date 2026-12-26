namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

sealed partial class ProcessDesk
{
    public async Task<JsonObject> Stock(Staff staff,string q,string batch,int page,int before,CancellationToken ct)
    {
        if(q.Length>100 || batch.Length>100 || page is <0 or >100000 || before<0)throw new Rule("请核对查询条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn,ct);
        var scope=await Access(db,staff,false);
        var args=new {demo,q=q.Trim(),batch,before,offsetRows=page*20,allLines=scope.Lines==null,
            lines=scope.Lines??Array.Empty<int>(),staff.Login,scope.Stock,scope.Review,scope.Approve};
        var value=await db.Get("""
            select (select site from group_identity) factory,@login actor,@stock stock,@approve approve,@review review,
              coalesce((select json_agg(t) from (
                select i.batch,i.product,i.bulk,i.line,i.bulk_phase,i.vessel,b.state,w.deadline,
                  case when w.source is null then '待入库'
                    when i.bulk_phase<>'终审通过' or exists(select from recalls where batch=b.code and status<>'已排除') then '隔离'
                    when w.deadline<=clock_timestamp() then '已到期' else '已入库' end status
                from industry_current i join batches b on b.code=i.batch join process_current p on p.batch=b.code
                left join bulk_windows w on w.source=b.code
                where i.rehearsal=@demo and i.industry='cosmetics' and (@allLines or i.line=any(@lines))
                  and (w.source is not null or (b.state='生产中' and p.stage->>'name'='灌装' and p.state='待开始'
                       and i.bulk_phase='终审通过' and not exists(select from bulk_uses u where u.batch=i.batch)))
                  and (@q='' or strpos(lower(i.bulk||' '||i.product||' '||i.batch),lower(@q))>0
                    or i.vessel=upper(@q) or exists(select from bulk_moves m where source=i.batch
                      and (vessel=upper(@q) or destination=upper(@q) or m.batch=@q)))
                order by b.started desc,i.batch desc limit 21 offset @offsetRows) t),'[]') rows
            """,args);
        if(batch!="")
        {
            var detail=await db.Get("""
                select i.batch,i.bulk,i.line,i.product,i.vessel,i.bulk_phase,i.bulk_code,i.targets->'kg' target,
                  w.kg,w.made,w.case_kg,w.expires,w.deadline,w.deadline<=clock_timestamp() expired,
                  exists(select from recalls where batch=i.batch and status<>'已排除') recalled,
                  w.pending,w.phase,w.code,w.failed,b.state,p.stage->>'name' step,p.state progress,
                  coalesce((select max(revision) from bulk_moves where source=@batch),0) revision,
                  coalesce((select json_agg(t order by vessel) from bulk_bins t where source=@batch),'[]') bins,
                  coalesce((select json_agg(t) from (
                     select l.*,o.line,b.state from bulk_lines l join batches b on b.code=l.batch join orders o on o.code=b.wo
                     where l.source=@batch and (@allLines or o.line=any(@lines)) order by b.started desc limit 100) t),'[]') uses,
                  coalesce((select json_agg(t) from (
                     select m.operation,m.revision,m.action,m.actor,m.note,m.created,m.kg,m.vessel,m.destination,m.until_at,m.batch,m.request,s.code sample
                     from bulk_moves m left join lab_samples s on s.operation=m.sample
                     where source=@batch and (@before=0 or revision<@before)
                       and (@allLines or m.batch is null or exists(select from process_current c where c.batch=m.batch and c.line=any(@lines)))
                     order by revision desc limit 31) t),'[]') history,
                  coalesce((select json_agg(t) from (
                     select m.operation,m.actor,m.vessel,m.kg,m.note from bulk_moves m where m.source=@batch and action='申请报损'
                      and not exists(select from bulk_moves d where d.request=m.operation) order by m.revision limit 50) t),'[]') losses,
                  coalesce((select json_agg(t) from (
                     select x.batch,x.line,x.vessel from industry_current x join batches d on d.code=x.batch
                     join process_current c on c.batch=d.code left join bulk_uses k on k.batch=x.batch
                     where x.rehearsal=@demo and x.industry=i.industry and x.product=i.product and x.vessel is not null
                       and d.state='生产中' and c.state<>'已完成' and (k.source=@batch or (c.revision=0
                         and not exists(select from allocations where batch=x.batch) and not exists(select from active_inputs where batch=x.batch)))
                       and sop_recipe(d.bom,d.rules)=sop_recipe(b.bom,b.rules) and d.unit_weights=b.unit_weights
                       and (d.rules->'caseKg') is not distinct from (b.rules->'caseKg') and x.plan->>'bulk'=i.plan->>'bulk'
                       and (@allLines or x.line=any(@lines)) order by x.line limit 200) t),'[]') targets
                from industry_current i join batches b on b.code=i.batch join process_current p on p.batch=i.batch
                left join bulk_windows w on w.source=b.code
                where i.batch=@batch and i.rehearsal=@demo and i.industry='cosmetics' and (@allLines or i.line=any(@lines))
                  and not exists(select from bulk_uses where batch=i.batch and source<>i.batch)
                """,args);
            if(detail["kg"]!=null)
                detail["balance"]=await db.Get("""
                    select a.*,d.*,l.kg-a.stored-a.lost-d.used-d.remaining difference
                    from bulk_lots l cross join lateral (select sum(kg) stored,sum(held) held,sum(loss) lost
                       from bulk_bins where source=l.source) a
                    cross join lateral (select sum(used) used,sum(remaining) remaining from bulk_lines where source=l.source) d
                    where l.source=@batch
                    """,args);
            value["detail"]=detail;
        }
        await tx.CommitAsync(ct);
        return value;
    }
}
