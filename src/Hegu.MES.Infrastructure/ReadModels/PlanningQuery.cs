namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;

static class PlanningQuery
{
    // One statement for all inputs. The planning read never locks production stock.
    internal const string Sql = """
      with pending as materialized (
        select o.code,o.line,o.day,o.product,o.plan,
          row_number() over(order by o.day,o.code) as pos
        from orders o where state='待开工' and day<=current_date+@days-1
      ), sales as materialized (
        select * from sales_progress where not cancelled
      ), blocked as (
        select lot from stock_counts where status='待确认'
        union select a.lot from wip_ancestors a join stock_counts c on a.ancestor=c.lot where c.status='待确认'
      ), usable as (
        select code,material,expires,qty from lots l
        where not frozen and not upstream_frozen(l.code) and expires>=current_date
          and not exists(select 1 from blocked where lot=l.code)
      ), running as (
        select o.*,b.code batch,b.qty reported,b.started::date started,
          greatest(o.plan-(select sum(qty) from batches where wo=o.code),0) remaining
        from orders o join batches b on b.wo=o.code and b.state='生产中' where o.state='生产中'
      ), jobs as (
        select p.code,p.product,p.day,p.line,p.plan boxes,'待开工' state,s.sale,1 as count,
          null::jsonb covered,0 as "currentOutput",null::date started,p.plan supply,null::jsonb snapshot
        from pending p left join sales_plans s on s.wo=p.code where pos<=1000
        union all
        select '汇总/'||day||'/'||line||'/'||product,product,day,line,sum(plan),'待开工',null,count(*),
          null,0,null,sum(plan),null from pending where pos>1000 group by day,line,product
        union all
        select r.code,r.product,current_date,r.line,r.remaining,'生产中',s.sale,1,
          (select jsonb_object_agg(m.material,m.qty) from (
             select material,sum(used) qty from (
               select l.material,case when e.action='remainder' then -e.qty else e.qty end used from events e join lots l on l.code=e.lot
                 where e.batch=r.batch and e.action in ('feed','sync','correct','reconcile','remainder','undoFeed')
               union all
               select l.material,a.qty from allocations a join usable l on l.code=a.lot where a.batch=r.batch
             ) u group by material
          ) m),r.reported,r.started,r.remaining+r.reported,
          case when p.rules ? 'plmVersion' then jsonb_build_object('code',b.product,'name',p.name,'bom',b.bom,
            'rates',coalesce(b.rules->'rates','{}'),'pack',1) end
        from running r join batches b on b.code=r.batch join products p on p.code=b.product left join sales_plans s on s.wo=r.code
        union all
        select code,product,due,0,remaining,'待排产',code,1,null,0,null,0,null
          from sales where remaining>0 and due<=current_date+@days-1
      )
      select json_build_object(
        'today',current_date,'at',now(),
        'incoming',(select json_agg(p) from (
            select material,due,sum(qty-received) qty,status='待审批' pending from purchase_orders
            where status in ('已批准','部分到货','待审批') group by 1,2,4
        ) p),
        'items',(select json_agg(m) from (select code,name,kind,unit,days from materials) m),
        'recipes',(select json_agg(f order by f.code) from (
          select p.code,p.name,p.bom,coalesce(p.rules->'rates','{}') rates,p.rules->>'wipMaterial' output,
          coalesce((p.rules->>'unitsPerCase')::int,1) pack,pr.product is not null preferred,
          coalesce(p.rules->>'plmStopped'='true',false) stopped
          from products p left join planning_recipe pr on pr.product=p.code
        ) f),
        'stock',(select json_agg(t) from (
          select material,least(expires,current_date+@days) expires,sum(qty) qty from usable
          where qty>0 group by 1,2
        ) t),
        'capacity',(select json_agg(c) from line_capacity c where day between current_date and current_date+@days-1),
        'sales',(select json_agg(d) from (select * from sales order by (remaining>0) desc,due,created desc limit 501) d),
        'jobs',(select json_agg(j) from (select * from jobs limit 10001) j)
      )::text
      """;

    internal sealed record Snapshot(DateOnly Today, DateTimeOffset At, PlanItem[]? Items, Formula[]? Recipes, PlanStock[]? Stock,
      Requirement[]? Jobs, JsonElement[]? Capacity, JsonElement[]? Sales, Incoming[]? Incoming);

    static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);

    public static async Task<object> Read(NpgsqlDataSource source, int days, CancellationToken ct)
    {
        if (days is < 1 or > 31) throw new Rule("计划范围为 1 至 31 天");
        await using var cmd = source.CreateCommand(Sql);
        cmd.Parameters.AddWithValue("days", days);
        var data = JsonSerializer.Deserialize<Snapshot>((string)(await cmd.ExecuteScalarAsync(ct))!, Wire)!;
        var jobs = data.Jobs ?? [];
        if (jobs.Length > 10000) throw new Rule("计划分组超过一万，请缩短日期范围");
        var plan = MaterialPlan.Build(data.Today, data.Items ?? [], data.Recipes ?? [], data.Stock ?? [], jobs);
        var available = (data.Stock ?? []).GroupBy(s => s.Material).ToDictionary(g => g.Key, g => g.Sum(s => s.Qty));
        var materials = (data.Items ?? []).ToDictionary(x => x.Code);
        var incoming = (data.Incoming ?? []).ToLookup(x => x.Material);
        var suggestions = plan.Needs.GroupBy(n => n.Material).Select(g =>
        {
            var pipeline = incoming[g.Key];
            var covered = IncomingSupply.Cover(data.Today, pipeline, g.Select(n => (n.Day, n.Shortage ?? 0)));
            return new
            {
                onOrder = pipeline.Where(x => !x.Pending).Sum(x => x.Qty),
                pending = pipeline.Where(x => x.Pending).Sum(x => x.Qty),
                covered,
                item = materials[g.Key],
                available = available.GetValueOrDefault(g.Key),
                demand = g.Sum(x => x.Demand ?? 0),
                used = g.Sum(x => x.Stock),
                expected = g.Sum(x => x.Expected),
                shortage = g.Sum(x => x.Shortage ?? 0),
                cases = g.Sum(x => x.Cases),
                firstCases = g.Where(x => x.Cases > 0).GroupBy(x => x.Day).OrderBy(x => x.Key).Select(x => x.Sum(n => n.Cases)).FirstOrDefault(),
                make = g.FirstOrDefault(x => x.Make != null)?.Make,
                day = g.Where(x => x.Shortage > 0).Select(x => (DateOnly?)x.Day).Min(),
                issue = g.FirstOrDefault(x => x.Issue != null)?.Issue,
                purchase = materials[g.Key].Kind == "半成品" ? 0 : decimal.Ceiling((g.Sum(x => x.Shortage ?? 0) - covered) * 1000) / 1000
            };
        }).OrderByDescending(x => x.issue != null).ThenByDescending(x => x.shortage > 0).ThenBy(x => x.day).ThenBy(x => x.item.Code);
        return new
        {
            data.Today,
            data.At,
            days,
            items = data.Items ?? [],
            recipes = data.Recipes ?? [],
            capacity = data.Capacity ?? [],
            sales = (data.Sales ?? []).Take(500),
            moreSales = data.Sales?.Length > 500,
            plan.Jobs,
            plan.Needs,
            suggestions
        };
    }
}
