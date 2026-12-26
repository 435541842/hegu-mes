namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed partial class LabDesk
{
    public async Task<object> Standards(Staff user,string industry,string item,string stage,string q,int page,CancellationToken ct)
    {
        if(page is <0 or >100000 || q.Length>96)throw new Rule("请核对标准筛选条件");
        if(item!="")ValidateKey(industry,item,stage);
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn,ct);
        var scope=await Access(db,user,"qstandards");
        var args=new{demo,industry,item,stage,q=q.Trim(),offsetRows=page*20};
        var result=await db.Get("""
            with latest as (
              select distinct on(industry,item,stage) industry,item,stage,revision,version,action,actor,retire,created
              from lab_standards where rehearsal=@demo and strpos(lower(item||' '||stage),lower(@q))>0
              order by industry,item,stage,revision desc)
            select (select site from group_identity) factory,
              coalesce((select json_agg(t) from (
                select d.*,case when not l.retire then l.version end live from latest d
                left join lab_live l on l.rehearsal=@demo and l.industry=d.industry and l.item=d.item and l.stage=d.stage
                order by (d.action='提交') desc,d.created desc,d.industry,d.item,d.stage limit 21 offset @offsetRows) t),'[]') rows
            """,args);
        result["actor"]=user.Login;
        result["edit"]=scope.Can("labDesign");
        result["industries"]=JsonSerializer.SerializeToNode(IndustryCatalog.Templates.Select(t=>new{t.Code,t.Name}),Web);
        result["categories"]=JsonSerializer.SerializeToNode(LabProtocol.Categories);
        result["stages"]=JsonSerializer.SerializeToNode(LabProtocol.Stages);
        if(item!="")
            result["detail"]=await db.Get("""
                with v as (select revision,version,action,retire,actor,note,protocol,created from lab_standards
                  where rehearsal=@demo and industry=@industry and item=@item and stage=@stage)
                select (select to_jsonb(t) from (select * from v order by revision desc limit 1) t) latest,
                  (select to_jsonb(t) from (select * from v where action='发布' order by revision desc limit 1) t) live,
                  coalesce((select json_agg(t) from (select revision,version,action,retire,actor,note,created,protocol->>'basis' basis
                    from v order by revision desc limit 30) t),'[]') history
                """,args);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<object> Samples(Staff user,string code,string q,string filter,int page,int before,string standard,CancellationToken ct)
    {
        if(page is <0 or >100000 || before<0 || code.Length>60 || q.Length>96 || standard.Length>96 ||
           filter is not ("" or "待检" or "隔离" or "待复核" or "待终审" or "模拟放行" or "终审通过" or "已拒绝" or "到期检验" or "留样到期" or "已处置"))
            throw new Rule("请核对样品筛选条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn,ct);
        var scope=await Access(db,user,"qms");
        var args=new {demo,code,filter,before,q=q.Trim(),standard=standard.Trim(),offsetRows=page*20,user.Login,
            allLines=scope.Profile==null,lines=scope.Profile?.Lines??Array.Empty<int>()};
        var result=await db.Get("""
            select (select site from group_identity) factory,now() stamp,
              coalesce((select json_agg(t) from (
                select i.*,v.version from bulk_ready i join lab_standards v on v.operation=i.publication
                where i.rehearsal=@demo and (@allLines or i.line=any(@lines))
                  and strpos(lower(i.batch||' '||i.lot||' '||i.product),lower(@standard))>0
                order by i.batch desc limit 60) t),'[]') ready,
              coalesce((select json_agg(t) from (select id,name from lines where @allLines or id=any(@lines) order by id) t),'[]') lines,
              coalesce((select json_agg(t) from (select operation,industry,item,stage,version,protocol->>'basis' basis from lab_live
                where rehearsal=@demo and not retire and strpos(lower(item||' '||stage),lower(@standard))>0
                order by (item=@standard) desc,item,industry,stage limit 60) t),'[]') standards,
              coalesce((select json_agg(t) from (
                select code,line,lot,industry,item,stage,version,phase,revision,due,expires,disposed,updated,(select batch from lab_bindings where sample=b.operation) batch from lab_board b
                where rehearsal=@demo and (@allLines or line=any(@lines))
                  and strpos(lower(code||' '||lot||' '||item),lower(@q))>0
                  and (@filter='' or case @filter when '到期检验' then due<=now()
                      when '留样到期' then expires<=now() and not disposed when '已处置' then disposed
                      else phase=@filter and not disposed end)
                order by updated desc,code limit 21 offset @offsetRows) t),'[]') rows
            """,args);
        result["rights"]=JsonSerializer.SerializeToNode(new {inspect=scope.Can("labInspect"),review=scope.Can("labReview"),
            decide=scope.Can("labDecide"),dispose=scope.Can("labDispose")});
        result["actor"]=user.Login;
        if(code!="")
        {
            var current=await db.One("""
                select b.*,exists(select from bulk_moves m where m.sample=b.operation) retest,(select batch from lab_bindings where sample=b.operation) batch,not exists(select from lab_events e where e.sample=b.operation and e.actor=@login and e.reading is not null) independent
                from lab_board b where b.code=@code and rehearsal=@demo and (@allLines or line=any(@lines))
                """,args);
            if(current!=null)
            {
                current["events"]=JsonNode.Parse(await db.Scalar("""
                    select coalesce(json_agg(t),'[]')::text from (
                      select e.operation,e.revision,e.action,e.reading,e.progress->>'phase' phase,e.actor,e.note,e.created from lab_events e
                      join lab_samples s on s.operation=e.sample where s.rehearsal=@demo and s.code=@code
                        and (@before=0 or e.revision<@before) order by e.revision desc limit 30) t
                    """,args));
                result["current"]=current;
            }
        }
        await tx.CommitAsync(ct);
        return result;
    }
}
