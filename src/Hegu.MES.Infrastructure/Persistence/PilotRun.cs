namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

static class PilotRun
{
    // A line limit is set at deployment. It never expands automatically on a signature.
    internal static readonly int Limit=Parse(Environment.GetEnvironmentVariable("MES_PILOT_LINE"));
    internal static int Parse(string? value)
    {
        if(value==null)return 0;
        if(!int.TryParse(value,System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,out var line) || line<=0)
            throw new InvalidOperationException("MES_PILOT_LINE 必须指定一条有效产线，退出试点时移除此配置");
        return line;
    }

    internal static async Task Require(Db db,int line)
    {
        if(Limit==0)return;
        if(line!=Limit)throw new Rule("当前节点仅允许试点产线生产",409);
        // Withdrawal and scope changes take the corresponding exclusive transaction lock.
        await db.Exec("select pg_advisory_xact_lock_shared(hashtextextended(current_schema()::text,4028))");
        if(!await db.Exists("""
            select 1 from (select item,decision,snapshot from launch_history where release=@release
                and rehearsal=@demo and item in ('试点产线','单线试点') order by seq desc limit 1) s
            where item='单线试点' and decision='签核' and (snapshot->>'pilotLine')::int=@line
            """,new{release=MesRelease.Version,demo=Environment.GetEnvironmentVariable("MES_DEMO")=="1",line}))
            throw new Rule("尚未签核本线试点或试点已撤回",409);
    }

    // The latest finished-goods batch opened on this line after the current pilot signature.
    // A review pins its batch. Subsequent production cannot silently replace that evidence.
    internal static async Task<JsonObject> Read(Db db,int line,long pilot,string batch)
    {
        var data=await db.Get("""
          with window_start as (
            select created from launch_history where seq=@pilot and item='单线试点' and decision='签核'
          ), candidate as (
            select b.code,b.wo,b.product,b.started,b.released,b.state,b.qty,b.labeled
            from batches b join orders o on o.code=b.wo cross join window_start s
            where o.line=@line and b.started>=s.created and b.started<=statement_timestamp()
              and not (b.rules ? 'wipMaterial') and (@batch='' or b.code=@batch)
            order by b.started desc,b.code desc limit 1
          )
          select @pilot as pilot, s.created as since,
            (select to_jsonb(c) from candidate c) as batch,
            (select count(*) from events e join candidate c on e.batch=c.code
              where e.action in ('feed','sync') and e.qty>0 and e.at>=s.created) feeds,
            (select count(distinct e.lot) from events e join candidate c on e.batch=c.code
              where e.action in ('feed','sync') and e.qty>0 and e.at>=s.created) lots,
            (select coalesce(sum(r.qty),0) from reports r join candidate c on c.code=r.batch
              where not r.voided and r.confirmed) confirmed,
            (select count(*) from reports r join candidate c on c.code=r.batch
              where not r.voided and not r.confirmed) pending,
            (select i.passed from inspections i join candidate c on c.code=i.batch
              where i.kind='终检' order by i.at desc,i.id desc limit 1) inspected,
            exists(select from recalls r join candidate c on c.code=r.batch where r.status<>'已排除') recalled
          from window_start s
          """,new{line,pilot,batch});
        var row=data["batch"]?.AsObject();
        string[] gaps=row==null?["请在签核后启动本线成品工单"]:new TrialBatch(
            row.Str("state")=="已放行" && row["released"]!=null,data.Flag("inspected"),data.Flag("recalled"),
            (long)data.Num("feeds"),(long)row.Num("qty"),(long)data.Num("confirmed"),(long)data.Num("pending")).Gaps();
        data["gaps"]=new JsonArray(gaps.Select(g=>(JsonNode)JsonValue.Create(g)!).ToArray());
        data["eligible"]=gaps.Length==0;
        return data;
    }
}
