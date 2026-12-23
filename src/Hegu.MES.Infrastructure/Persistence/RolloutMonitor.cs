namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;

internal sealed record RolloutIncident(long Pilot,int Wave,int Line,string Kind,string Operator,string Approver);

internal static class RolloutMonitor
{
    // One read for the whole plan. Nothing on the scan path changes a production permit.
    internal static async Task<Dictionary<string,RolloutIncident>> Collect(Db db,bool demo,
        Dictionary<string,OperationSignal> signals)
    {
        Dictionary<string,RolloutIncident> incidents=[];
        var state=await db.One("""
            with latest as (
                select seq,decision,item from launch_history where release=@release and rehearsal=@demo
                and item in ('试点产线','单线试点') order by seq desc limit 1
            )
            select p.seq,h.snapshot->'rollout' plan from latest p join launch_history h on h.seq>p.seq
              and h.release=@release and h.rehearsal=@demo and h.item='灰度投产'
              and (h.snapshot->>'pilotSeq')::bigint=p.seq
            where p.item='单线试点' and p.decision='签核' order by h.seq desc limit 1
            """,new{release=MesRelease.Version,demo});
        if(state==null)return incidents;
        var pilot=(long)state.Num("seq");
        var permit=await PilotRun.CurrentAdmission(db,pilot,demo);
        var plan=state["plan"]!.Deserialize<RolloutPlan>(ProgressiveRollout.Web)!.AtCredential(permit);
        var monitored=plan.Rows.Where(r=>r.Opening!=Guid.Empty).ToDictionary(r=>r.Line);
        if(monitored.Count==0)return incidents;

        var rows=JsonNode.Parse(await db.Scalar("""
            with clock as (select statement_timestamp() t,production_date(statement_timestamp()) d),
            expiry as (
                select least(h.created+interval '24 hours',
                    case when t<shift_at(d,true) then shift_at(d,true) else shift_at(d+1,false) end,
                    (select min((p->>'created')::timestamptz)+interval '24 hours'
                       from jsonb_array_elements(h.snapshot->'proofs') p where p->>'item'=any(@proofs))
                  )<=t+interval '10 minutes' soon
                from clock,launch_history h where h.seq=@permit
            ), outstanding as (
                select o.line,bool_or(g.expires<=statement_timestamp()) expired from grants g
                  join allocations a on a.id=g.allocation join batches b on b.code=a.batch
                  join orders o on o.code=b.wo where g.active group by o.line
            ), quality as (
                select distinct o.line from open_issues q join batches b on b.code=q.batch join orders o on o.code=b.wo
            ), recalled as (
                select distinct o.line from recalls r join batches b on b.code=r.batch join orders o on o.code=b.wo
                where r.status<>'已排除'
            )
            select coalesce(jsonb_agg(s),'[]')::text from (
                select l.id,l.name,
                  exists(select from line_cases c where c.line=l.id and c.resumed is null) stopped,
                  exists(select from andon_calls c where c.line=l.id and c.closed is null) calling,
                  l.id in (select line from quality) quality,l.id in (select line from recalled) recall,
                  not exists(select from terminals t where t.line=l.id and t.active and t.proof is not null
                     and t.terminal is not null and not exists(select from device_faults f
                       where f.line=l.id and f.device=t.device and f.closed is null)) missing,
                  a.line is not null offline,a.expired,
                  exists(select from orders o where o.line=l.id and o.state='生产中') running,
                  (select soon from expiry) soon
                from lines l left join outstanding a on a.line=l.id where l.id=any(@lines)
            ) s
            """,new{permit,lines=monitored.Keys.ToArray(),proofs=LaunchReview.Items.Append(LaunchReview.Result).ToArray()}))!.AsArray();
        foreach(var node in rows)
        {
            var s=node!.AsObject();
            var row=monitored[s.Int("id")];
            var observation=new RolloutObservation(s.Flag("stopped"),s.Flag("calling"),s.Flag("quality"),
                s.Flag("recall"),!demo && s.Flag("missing"),s.Flag("offline"),s.Flag("expired"),
                s.Flag("running"),s.Flag("soon"));
            foreach(var risk in observation.Evaluate(row.Status))
            {
                var code=$"rollout-{pilot}-{row.Wave}-{row.Line}-{risk.Key}";
                var title=$"灰度第{row.Wave}批 · {row.Line}号线 · {risk.Name}";
                signals.Add(code,new(code,title,risk.Severity,$"{row.Status} · {risk.Advice}"));
                incidents.Add(code,new(pilot,row.Wave,row.Line,risk.Key,row.Operator,row.Approver));
            }
        }
        return incidents;
    }

    internal static Task<int> Record(Db db,long alert,RolloutIncident incident) => db.Exec("""
        insert into rollout_incidents(alert,event,pilot,wave,line,kind,operator_login,approver,raised)
        select a.id,a.revision,@pilot,@wave,@line,@kind,@operator,@approver,e.created
        from ops_alerts a join ops_alert_events e on e.alert=a.id and e.revision=a.revision where a.id=@alert
        """,new{alert,incident.Pilot,incident.Wave,incident.Line,incident.Kind,incident.Operator,incident.Approver});

    // The existing factory alert lock serializes two API nodes. A stage is addressed once,
    // even if the directory changes between samples. Disabled accounts never inherit deliveries.
    internal static Task<int> Notify(Db db,bool demo) => db.Exec("""
        with admins as materialized (
            select login,revision::text stamp from users where enabled and role_key='admin'
                and not (@demo and login='admin')
            union all select 'admin','demo' where @demo
        ), due as (
            select r.alert,r.event,s.stage,s.recipient from ops_alerts a
            cross join lateral (select * from rollout_incidents where alert=a.id order by event desc limit 1) r
            cross join lateral (values (0,0,r.operator_login),(1,10,r.approver),(2,30,'')) s(stage,minutes,recipient)
            where a.rehearsal=@demo and a.active and a.state<>'已关闭' and a.code like 'rollout-%'
              and statement_timestamp()>=r.raised+make_interval(mins=>s.minutes)
              and not exists(select from rollout_notices n where n.alert=r.alert and n.event=r.event and n.stage=s.stage)
        )
        insert into rollout_notices(alert,event,stage,recipient,stamp,fallback)
        select d.alert,d.event,d.stage,u.login,u.stamp,d.stage<2 and d.recipient<>u.login
          from due d join admins u on d.stage=2 or d.recipient=u.login
            or not exists(select from admins valid where valid.login=d.recipient)
        on conflict do nothing
        """,new{demo});

    internal static async Task Attach(Db db,JsonArray rows,JsonObject? detail)
    {
        var items=rows.Select(r=>r!.AsObject()).ToList();
        if(detail!=null)items.Add(detail);
        if(items.Count==0)return;
        var ids=items.Select(r=>(long)r.Num("id")).Distinct().ToArray();
        var data=JsonNode.Parse(await db.Scalar("""
            with latest as (
                select distinct on(alert) * from rollout_incidents where alert=any(@ids)
                order by alert,event desc
            )
            select coalesce(jsonb_object_agg(alert,q),'{}')::text from (
                select r.*,s.stage,s.notices,
                  case when s.stage=0 then r.raised+interval '10 minutes'
                       when s.stage=1 then r.raised+interval '30 minutes' end next_due
                from latest r cross join lateral (
                    select coalesce(max(stage),-1) stage,
                      coalesce(jsonb_agg(jsonb_build_object('stage',stage,'recipient',recipient,
                          'created',created,'fallback',fallback) order by stage,recipient),'[]') notices
                    from rollout_notices n where n.alert=r.alert and n.event=r.event
                ) s
            ) q
            """,new{ids}))!.AsObject();
        foreach(var row in items)
            if(data[row.Str("id")] is JsonObject risk)row["risk"]=risk.DeepClone();
    }
}
