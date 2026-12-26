namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;
using System.Text.Json;

static class ProductionBoard
{
    static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);

    public static async Task<JsonObject> Read(NpgsqlDataSource source, Staff staff, bool demo, CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var db = new Db(conn, ct);
        if (!await staff.Valid(db,demo,false)) throw AccessProfile.Denied();
        var profile = staff.Role == "custom" ? await ScopedAccess.Load(db,staff) : null;
        var now = DateTimeOffset.UtcNow;
        bool Has(string menu) => profile!.Roles.Any(r => r.Menus.Contains(menu) && (r.Until == null || r.Until > now));
        if (profile != null && !Has("screen") && !Has("command")) throw AccessProfile.Denied();
        var metrics = profile == null ? staff.Role is "admin" or "leader" or "operator" or "viewer" : Has("oee");
        var args = new { chosen = (DateOnly?)null, unrestricted = profile == null, scope = profile?.Lines ?? [] };
        var board = await db.Get(Query,args);
        board["efficiencyVisible"] = metrics;
        if (metrics)
        {
            var samples = await db.Get(Efficiency,args);
            var groups = samples["samples"]!.AsArray().Select(n => n!.AsObject()).ToLookup(x => x.Int("line"));
            foreach (var line in board["lines"]!.AsArray().Select(n => n!.AsObject()))
            {
                var rows = groups[line.Int("id")];
                var latest = rows.FirstOrDefault();
                if (latest == null) continue;
                var value = BoardEfficiency.From(rows.Select(x =>
                    (x.Num("planned"),x.Num("lost"),x.Num("ideal"),x.Int("total"),x.Int("rejects"))));
                line["efficiency"] = JsonSerializer.SerializeToNode(new {
                    day = latest.Str("day"), shift = latest.Str("shift"), value.Percent,value.Samples,value.Abnormal
                },Wire);
            }
        }
        return board;
    }

    // One production-day snapshot. No photo, stock, grant id, free-text note or personal data on public displays.
    const string Query = ProductionDay.Rollup + """
        , visible as materialized (
          select id,name from lines where @unrestricted or id=any(@scope)
        ), working as materialized (
          select b.* from visible l join orders o on o.line=l.id and o.state='生产中'
          join batches b on b.wo=o.code and b.state='生产中'
        )
        """ + BatchWindow.Metrics + """
        , risks as (
          select r.line,r.kind,count(*) amount from line_risks r join visible v on v.id=r.line group by r.line,r.kind
        ), amounts_today as (
          select line,sum(confirmed) filter(where shift='白班') as day,
            sum(confirmed) filter(where shift='夜班') as night,sum(pending) as pending
          from slots group by line
        ), hourly as (
          select o.line,floor(extract(epoch from r.occurred_at-d.starts)/3600)::int slot,sum(r.qty) qty
          from bounds d join reports r on r.occurred_at>=d.starts and r.occurred_at<=now()
          join batches b on b.code=r.batch join orders o on o.code=b.wo join visible v on v.id=o.line
          where r.confirmed and not r.voided group by o.line,slot
        ), overview as (
          select v.id,v.name,o.code wo,b.code batch,p.name product,b.qty,t.yield_pct yield,
            a.day,a.night,a.pending,coalesce(pl.plan,0) plan,
            coalesce((select json_object_agg(kind,amount) from risks where line=v.id),'{}') risks,
            coalesce((select json_object_agg(slot,qty) from hourly where line=v.id),'{}') hours,
            (select json_build_object('total',count(*),'late',count(*) filter(where x.state='待响应' and x.due<=now()),
                'waiting',count(*) filter(where x.state='待响应'),'kinds',json_agg(distinct x.kind))
              from andon_calls x where x.line=v.id and x.closed is null having count(*)>0) andon,
            case when c.id is not null then json_build_object('id',c.id,'cause',c.cause,'opened',c.opened,
                'due',c.due,'pending',c.applicant is not null) end stop,
            case when b.code is not null then array_remove(array[
              case when exists(select from allocations x join lots m on m.code=x.lot where x.batch=b.code
                and x.qty>0 and (m.frozen or m.expires<current_date or upstream_frozen(m.code))) then '冻结或过期' end,
              case when exists(select from industry_current x where x.batch=b.code and
                 (x.bulk_phase in ('隔离','已拒绝') or x.final_phase in ('隔离','已拒绝'))) then '专项质检异常' end,
              case when not exists(select from industry_logs x where x.batch=b.code and x.action='清场')
                and not exists(select from inspections i where i.batch=b.code and i.kind='清场' and i.passed
                and i.photo is not null) then '待清场' end,
              case when b.due<=now() or (b.rules->>'mode'='数量' and b.qty>=(b.rules->>'limit')::numeric)
                then '已到分批条件' end,
              case when coalesce((select max(occurred_at) from reports where batch=b.code and not voided),b.started)
                +make_interval(mins=>coalesce((b.config->>'interval')::int,60))<=now() then '报工到期' end
            ],null) else array[]::text[] end reminders
          from visible v join amounts_today a on a.line=v.id
          left join (select line,sum(plan) plan from orders where day=(select d from bounds) group by line) pl on pl.line=v.id
          left join orders o on o.line=v.id and o.state='生产中'
          left join working b on b.wo=o.code left join products p on p.code=b.product
          left join window_totals t on t.batch=b.code left join line_cases c on c.line=v.id and c.resumed is null
        )
        select now() as now,d as day,current_shift as shift,starts,ends,
          coalesce((select json_agg(x order by id) from overview x),'[]') as lines from bounds
        """;

    // Use only the most recent recorded, completed shift per line in the seven-day window.
    const string Efficiency = """
        with samples as materialized (
          select e.line,e.day,e.shift,e.planned,e.lost,e.ideal,e.total,e.rejects,
            dense_rank() over(partition by e.line order by e.day desc,(e.shift='夜班') desc) as position
          from machine_metrics e
          where (@unrestricted or e.line=any(@scope))
            and e.day between production_date(now())-6 and production_date(now())
            and (case when e.shift='夜班' then shift_at(e.day+1,false) else shift_at(e.day,true) end)<=now()
        )
        select coalesce(json_agg(r),'[]') samples from samples r where position=1
        """;
}
