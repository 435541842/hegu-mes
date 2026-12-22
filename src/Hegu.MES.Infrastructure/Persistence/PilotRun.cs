namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

static class PilotRun
{
    // The configured pilot is the baseline. Only an explicit release of an approved line expands it.
    internal static readonly int Limit=Parse(Environment.GetEnvironmentVariable("MES_PILOT_LINE"));
    internal static int Parse(string? value)
    {
        if(value==null)return 0;
        if(!int.TryParse(value,System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,out var line) || line<=0)
            throw new InvalidOperationException("MES_PILOT_LINE 必须指定一条有效产线，退出试点时移除此配置");
        return line;
    }

    // Only observing lines need a live credential. Do not aggregate six shifts for every scan.
    // Compare against the site's actual schedule, including overnight shifts and schedule changes.
    internal static async Task<long> CurrentAdmission(Db db,long pilotSeq,bool demo)
    {
        var seq=await db.Scalar("""
            with last_change as (
                select seq,created,item,decision,snapshot from launch_history
                where release=@release and rehearsal=@demo and seq>@pilotSeq and item<>'灰度投产'
                order by seq desc limit 1
            ), clock as (select statement_timestamp() t,production_date(statement_timestamp()) d)
            select seq from last_change,clock
            where item='扩线准入' and decision='签核' and (snapshot->>'pilotSeq')::bigint=@pilotSeq
              and created<=t and created>t-interval '24 hours'
              and created>=case when t>=shift_at(d,true) then shift_at(d,true) else shift_at(d,false) end
              and not exists(select 1 from jsonb_array_elements(snapshot->'proofs') p
                    where p->>'item'=any(@proofs) and (p->>'created')::timestamptz<=t-interval '24 hours')
            """,new{pilotSeq,demo,release=MesRelease.Version,proofs=LaunchReview.Items.Append(LaunchReview.Result).ToArray()});
        return seq=="" ? 0 : long.Parse(seq);
    }

    internal static async Task Require(Db db,int line)
    {
        if(Limit==0)return;
        await db.Exec("select pg_advisory_xact_lock_shared(hashtextextended(current_schema()::text,4028))");
        var demo=Environment.GetEnvironmentVariable("MES_DEMO")=="1";
        var access=await db.One("""
            with baseline as (
                select seq,item,decision,snapshot from launch_history where release=@release
                  and rehearsal=@demo and item in ('试点产线','单线试点') order by seq desc limit 1
            )
            select b.seq,case when @line=@pilot then '试点' else r->>'status' end status,
                   (r->>'admission')::bigint admission
            from baseline b left join lateral (
                select snapshot->'rollout'->'rows' rows from launch_history
                where @line<>@pilot and release=@release and rehearsal=@demo and item='灰度投产'
                  and seq>b.seq order by seq desc limit 1
            ) w on true left join lateral jsonb_array_elements(w.rows) r on (r->>'line')::int=@line
            where b.item='单线试点' and b.decision='签核' and (b.snapshot->>'pilotLine')::int=@pilot
            """,new{release=MesRelease.Version,demo,line,pilot=Limit});
        if(access?.Str("status") is "试点" or "已验收") return;
        if(access?.Str("status") is "观察中" or "观察暂停")
        {
            if(access.Str("status")=="观察中" && access.Num("admission")>0 &&
                access.Num("admission")==await CurrentAdmission(db,(long)access.Num("seq"),demo)) return;
            throw new Rule("观察暂停，请重新核账、独立审批并恢复该线",409);
        }
        throw new Rule("该线尚未签核试点、未放线或已回退",409);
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
        return Assess(data,"请在签核后启动本线成品工单");
    }

    internal static JsonObject Assess(JsonObject data,string missing)
    {
        var row=data["batch"]?.AsObject();
        string[] gaps=row==null?[missing]:new TrialBatch(
            row.Str("state")=="已放行" && row["released"]!=null,data.Flag("inspected"),data.Flag("recalled"),
            (long)data.Num("feeds"),(long)row.Num("qty"),(long)data.Num("confirmed"),(long)data.Num("pending")).Gaps();
        data["gaps"]=new JsonArray(gaps.Select(g=>(JsonNode)JsonValue.Create(g)!).ToArray());
        data["eligible"]=gaps.Length==0;
        return data;
    }
}
