namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;
using Npgsql;

static class PeriodQuery
{
    internal const string Summary="""
        select count(*) batches,count(distinct wo) orders,count(*) filter(where actual is null) missing,
          count(*) filter(where qty<=0) invalid,count(*) filter(where standard is null) no_standard,
          case when bool_and(actual is not null) then sum(actual) end actual,
          case when bool_and(standard is not null) then sum(standard) end standard,
          sum(actual) filter(where not coalesce((s->>'intermediate')::bool,false)) finished,
          sum(actual) filter(where (s->>'intermediate')::bool) intermediate,
          sum((detail->>'materials')::numeric) materials,
          sum((detail->>'labor')::numeric+coalesce((s->>'labor')::numeric,0)) labor,
          sum((detail->>'overhead')::numeric) overhead,sum((s->>'depreciation')::numeric) depreciation,
          sum((s->>'water')::numeric) water,sum((s->>'power')::numeric) power,
          sum((s->>'gas')::numeric) gas,sum((s->>'steam')::numeric) steam,
          min((s->>'revision')::int) pool_revision
        from (select *,detail->'allocation' s from cost_results where run=@run and cost_month(closed)=@period) results
        """;

    public static async Task<JsonObject> Read(NpgsqlDataSource source,Staff staff,string? month,int page,int history,CancellationToken ct)
    {
        if(page is <0 or >1000000 || history is <0 or >1000000)throw new Rule("分页超出范围");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        if(staff.Role=="custom")
        {
            if(!(await ScopedAccess.Load(db,staff)).Roles.Any(r=>r.Menus.Contains("costing")))throw AccessProfile.Denied();
        }
        else if(staff.Role is not ("admin" or "viewer"))throw AccessProfile.Denied();
        var today=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));
        var period=CostPeriod.Month(month??today.ToString("yyyy-MM"),today,false);
        var state=await db.Get("""
            select (select to_jsonb(p) from current_pools p where period=@period) pool,
                (select to_jsonb(j) from cost_periods j where period=@period) journal,
                exists(select 1 from meter_current where billing and starts<=@period and (ends is null or ends>=@period)) metered,
                (select max(period) from cost_periods where kind='结转') last_closed,
                (select code from cost_runs order by created desc,code limit 1) latest,
                (select count(*) from batches where cost_month(closed)=@period) expected,
                (select coalesce(json_agg(h order by revision desc),'[]') from
                   (select * from cost_journal where period=@period order by revision desc limit 11 offset @history) h) history
            """,new {period,history=history*10});
        var locked=state["journal"]?["kind"]?.ToString()=="结转";
        var run=locked?state["journal"]!["run"]!.ToString():state.Str("latest");
        var args=new {period,run,skip=page*40};
        state["summary"]=await db.Get(Summary,args);
        state["maintenance"]=await db.Get("""
            select count(*) jobs,count(*) filter(where direct is null) incomplete,
              sum(direct) confirmed,sum(loss) losses,
              count(*) filter(where downtime is not null and loss is null) missing_rate
            from eam_costs where status='已验收' and cost_month(updated)=@period
            """,args);
        state["month"]=period.ToString("yyyy-MM");
        state["today"]=today.ToString("yyyy-MM");
        state["run"]=run;
        state["locked"]=locked;
        var rows=await db.Get("""
            select coalesce(json_agg(x),'[]') items from (
              select batch,wo,product,qty,actual,standard,closed,detail->'allocation' allocation,
                detail->'materials' materials,detail->'labor' labor,detail->'overhead' overhead
              from cost_results where run=@run and cost_month(closed)=@period order by closed,batch limit 41 offset @skip
            ) x
            """,args);
        state["rows"]=rows["items"]!.DeepClone();
        foreach(var (key,max) in new[]{("history",10),("rows",40)})
        {
            var values=state[key]!.AsArray();
            state[key+"More"]=values.Count>max;
            if(values.Count>max)values.RemoveAt(max);
        }
        return state;
    }

    public static async Task<object> Export(NpgsqlDataSource source,string digest,string auth,long after,int limit,CancellationToken ct)
    {
        if(digest.Length!=64 || !digest.All(Uri.IsHexDigit) || auth.Length!=71 ||
            !auth.StartsWith("Bearer ",StringComparison.Ordinal) ||
            !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(digest),SHA256.HashData(Encoding.UTF8.GetBytes(auth[7..]))))
            throw new Rule("ERP 凭据未配置或无效",403);
        if(after<0 || limit is <1 or >100)throw new Rule("请核对游标，每次读取 1 至 100 张凭证");
        await using var conn=await source.OpenConnectionAsync(ct);
        var result=await new Db(conn, ct).Get("""
            select coalesce(json_agg(x order by seq),'[]') items from (
              select seq,period,kind,voucher,reversal_of,run,amount::text amount,lines,created,'CNY' currency
              from cost_journal where seq>@after order by seq limit @take
            ) x
            """,new{after,take=limit+1});
        var items=result["items"]!.AsArray();
        bool more=items.Count>limit;
        if(more)items.RemoveAt(limit);
        return new {items,more,next=items.Count==0?after:items[^1]!["seq"]!.GetValue<long>()};
    }
}
