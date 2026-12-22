namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;
static class ManagementQuery
{
    public static async Task<string> Read(NpgsqlDataSource source, DateOnly from, DateOnly to, CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        // Keep order achievement (ordered by plan date) separate from physical activity by shift.
        var result = await new Db(conn, ct).Scalar("""
          with days as materialized (
            select d,shift_at(d,false) am, shift_at(d,true) pm, shift_at(d+1,false) tomorrow
            from (select @fromDay::date+n d from generate_series(0,@toDay::date-@fromDay::date) n) dates
          ), activity as (
            select batch,occurred_at as happened,
              case when confirmed then qty else 0 end confirmed,
              case when confirmed then 0 else qty end pending,
              case when confirmed then scrap_kg end scrap,
              case when confirmed then loose_kg end loose,
              0 inspected,0 failed,0 shipped
            from reports where not voided and occurred_at>=shift_at(@fromDay,false) and occurred_at<shift_at(@toDay+1,false)
            union all
            select batch,at,0,0,null,null,1,case when passed then 0 else 1 end,0 from inspections
            where at>=shift_at(@fromDay,false) and at<shift_at(@toDay+1,false)
            union all
            select batch,at,0,0,null,null,0,0,qty from shipments
            where at>=shift_at(@fromDay,false) and at<shift_at(@toDay+1,false)
          ), totals as (
            select d.day, o.line,b.product,p.name,case when b.rules ? 'wipMaterial' then '半成品' else '成品' end as output_type,case when a.happened<d.pm then '白班' else '夜班' end shift,
              sum(a.confirmed) confirmed,sum(a.pending) pending,sum(a.shipped) shipped,
              sum(a.inspected) inspected,sum(a.failed) failed,
              case when count(*) filter(where a.confirmed>0)=count(a.scrap) then sum(a.scrap) end scrap,
              case when count(*) filter(where a.confirmed>0)=count(a.loose) then sum(a.loose) end loose
            from activity a join days d(day,am,pm,tomorrow) on a.happened>=d.am and a.happened<d.tomorrow
            join batches b on b.code=a.batch join orders o on o.code=b.wo join products p on p.code=b.product
            group by d.day,o.line,b.product,p.name,output_type,shift
          ), plans as (
            select o.code,o.line,o.day,o.plan,o.state,coalesce(sum(b.qty),0) done
            from orders o left join batches b on b.wo=o.code
            where o.day between @fromDay and @toDay group by o.code
          )
          select json_build_object('at',now(),'from',@fromDay,'to',@toDay,
            'activity',coalesce((select json_agg(t order by day,line,shift,product) from totals t),'[]'),
            'planTotals',(select json_agg(v) from (select line,sum(plan) plan,sum(done) done,count(*) n from plans group by line) v),
            'orders',coalesce((select json_agg(p order by day,line,code) from (select * from plans order by day,line,code limit 1000) p),'[]')
          )::text
          """, new { fromDay = from, toDay = to });
        return result;
    }
}
