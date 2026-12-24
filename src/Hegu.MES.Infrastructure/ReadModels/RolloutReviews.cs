namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

static class RolloutReviews
{
    // Keep event boundaries even if an activation lies outside the reporting window.
    // Order by the immutable incident keys, not notification times or the current case revision.
    public static async Task<JsonObject> Read(NpgsqlDataSource source, Staff actor, bool demo, int days,
        long pilot, int wave, int line, string kind, long before, int revision, CancellationToken ct)
    {
        if(actor.Role!="admin")throw AccessProfile.Denied();
        if(days is not (7 or 30 or 90) || pilot<0 || wave<0 || line<0 || kind.Length>32 ||
           kind.Any(c=>c is <'a' or >'z') || before<0 || revision<0 || (before==0)!=(revision==0))
            throw new Rule("请核对复盘周期、试点、批次、产线、类型和翻页位置");
        await using var conn=await source.OpenConnectionAsync(ct);
        var result=await new Db(conn,ct).Get("""
            with scoped as (
                select i.alert,i.event,i.pilot,i.wave,i.line,i.kind,i.raised,
                    a.release,a.title,a.severity,a.owner,a.state,
                    lag(i.alert) over signal prior_alert,
                    lead(i.event) over ticket next_event
                from rollout_incidents i join ops_alerts a on a.id=i.alert
                where a.rehearsal=@demo and (@pilot=0 or i.pilot=@pilot) and (@wave=0 or i.wave=@wave)
                  and (@line=0 or i.line=@line) and (@kind='' or i.kind=@kind)
                window signal as (partition by i.pilot,i.wave,i.line,i.kind order by i.alert,i.event),
                       ticket as (partition by i.alert order by i.event)
            ), cycles as materialized (
                select s.*,e.responded,e.recovered,e.returned,
                    round(extract(epoch from e.responded-s.raised)) response_seconds,
                    round(extract(epoch from e.recovered-s.raised)) recovery_seconds,
                    n.stage,n.deliveries,n.fallback
                from scoped s
                cross join lateral (
                    select min(created) filter(where action in ('认领','接管','提交处理')) responded,
                           min(created) filter(where action='信号恢复') recovered,
                           count(*) filter(where action='退回') returned
                    from ops_alert_events where alert=s.alert and revision>s.event
                        and (s.next_event is null or revision<s.next_event)
                ) e
                cross join lateral (
                    select coalesce(max(stage),-1) stage,count(*) deliveries,coalesce(bool_or(fallback),false) fallback
                    from rollout_notices where alert=s.alert and event=s.event
                ) n
                where s.raised between statement_timestamp()-@days*interval '24 hours' and statement_timestamp()
            ), totals as (
                select line,count(*) cycles,count(distinct alert) tickets,
                    count(*) filter(where recovered is null) active,
                    count(*) filter(where recovered is null and severity='严重') critical,
                    count(*) filter(where next_event is null and recovered is not null and state<>'已关闭') pending,
                    count(distinct alert) filter(where state='已关闭') closed,
                    count(*) filter(where prior_alert=alert) repeated,
                    count(*) filter(where prior_alert<>alert) reopened,
                    count(*) filter(where stage>=1) escalated,count(*) filter(where stage=2) broadcast,
                    count(*) filter(where fallback) fallback,coalesce(sum(deliveries),0) deliveries,
                    count(*) filter(where responded is null) missing,coalesce(sum(returned),0) returned,
                    round(avg(response_seconds)) response,round(avg(recovery_seconds)) recovery
                from cycles group by grouping sets ((),(line))
            )
            select statement_timestamp() as sampled,@days as days,@demo as demo,
                (select to_jsonb(t) from totals t where line is null) summary,
                coalesce((select jsonb_agg(t order by critical desc,active desc,reopened desc,repeated desc,line)
                    from totals t where line is not null),'[]') lines,
                coalesce((select jsonb_agg(r order by alert desc,event desc) from (
                    select * from cycles where @before=0 or (alert,event)<(@before,@revision)
                    order by alert desc,event desc limit 21
                ) r),'[]') rows
            """,new{demo,days,pilot,wave,line,kind,before,revision});
        foreach(var item in result["lines"]!.AsArray())
        {
            var row=item!.AsObject();
            row["advice"]=new RolloutReview((int)row.Num("active"),(int)row.Num("critical"),(int)row.Num("pending"),
                (int)row.Num("reopened"),(int)row.Num("repeated"),(int)row.Num("missing")).Advice;
        }
        var rows=result["rows"]!.AsArray();
        result["more"]=rows.Count>20;
        if(rows.Count>20)rows.RemoveAt(20);
        return result;
    }
}
