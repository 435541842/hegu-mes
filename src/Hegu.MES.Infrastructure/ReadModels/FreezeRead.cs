namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

sealed partial class FreezeDesk
{
    public async Task<object> Read(Staff staff,bool history,long before,long ticket,long eventBefore,string lot,bool summary,CancellationToken ct)
    {
        if(before<0 || ticket<0 || eventBefore<0 || lot.Length>200) throw new Rule("请核对批号或分页位置");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        var rights=await Access(db,staff,false);
        var rows=JsonNode.Parse(await db.Scalar("""
            with page as (
              select s.* from stop_orders s join lots l on l.code=s.lot
              where ((@ticket>0 and s.id=@ticket) or (@ticket=0 and (s.released is not null)=@history))
                and (@before=0 or s.id<@before) and (@lot='' or s.lot=@lot)
                and (@unrestricted or l.zone=any(@zones))
                and (@quality or exists(select from stop_tasks t join lots m on m.code=t.material_lot
                    where t.ticket=s.id and (@unrestricted or (t.line=any(@lines) and m.zone=any(@zones)))))
              order by s.id desc limit 16
            )
            select coalesce(json_agg(r order by id desc),'[]')::text from (
              select p.*,p.due<=clock_timestamp() and p.pending>0 overdue,
                coalesce((select json_agg(k order by k.line,k.device,k.id) from (
                  select t.*,exists(select from grants g where g.active and g.id=any(t.reserved_ids)) unsettled
                  from stop_tasks t join lots m on m.code=t.material_lot where not @summary and t.ticket=p.id
                    and (@unrestricted or (t.line=any(@lines) and m.zone=any(@zones)))
                ) k),'[]') tasks,
                coalesce((select json_agg(h order by h.seq desc) from (
                  select e.seq,e.task,e.action,e.actor,e.note,e.created,e.shift
                  from stop_events e where not @summary and e.ticket=p.id and (@eventBefore=0 or e.seq<@eventBefore)
                    and (@unrestricted or e.task is null or exists(
                        select from stop_tasks t join lots m on m.code=t.material_lot
                        where t.id=e.task and t.line=any(@lines) and m.zone=any(@zones)))
                  order by e.seq desc limit 21
                ) h),'[]') events
              from page join stop_progress p on p.id=page.id
            ) r
            """,new {summary,history,before,ticket,eventBefore,lot=lot.Trim(),unrestricted=rights.All,
                zones=rights.Zones??[],lines=rights.Lines??[],rights.Quality}))!.AsArray();
        var more=rows.Count>15;
        if(more) rows.RemoveAt(15);
        return new {rows,more,rights.Lead,rights.Quality,rights.Feed};
    }
}
