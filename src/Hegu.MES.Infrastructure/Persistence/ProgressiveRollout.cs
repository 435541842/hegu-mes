namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;

internal sealed class ProgressiveRollout(RolloutPlan plan,long pilotSeq,int pilot,long admission,bool demo)
{
    internal static readonly JsonSerializerOptions Web=new(JsonSerializerDefaults.Web);

    // One query for all observation lines. Only work started after the individual release counts.
    private async Task<JsonObject> Proofs(Db db)
    {
        var result=new JsonObject();
        var observing=plan.Rows.Where(r=>r.Status=="观察中").ToArray();
        if(observing.Length==0) return result;
        var json=await db.Scalar("""
            with windows as (
              select w.line,h.created from unnest(@lines,@starts) as w(line,opening)
              join launch_history h on h.operation=w.opening and h.item='灰度投产'
                and h.release=@release and h.rehearsal=@demo and h.seq>@pilotSeq
            ), candidates as (
              select distinct on(o.line) o.line,b.code,b.wo,b.product,b.started,b.released,b.state,b.qty,b.labeled
              from windows w join orders o on o.line=w.line join batches b on b.wo=o.code
              where b.started>=w.created and b.started<=statement_timestamp() and not (b.rules ? 'wipMaterial')
              order by o.line,b.started desc,b.code desc
            )
            select coalesce(jsonb_object_agg(s.line,s),'{}')::text from (
              select w.line,w.created since,to_jsonb(c) batch,
                (select count(*) from events e where e.batch=c.code and e.action in ('feed','sync')
                    and e.qty>0 and e.at>=w.created) feeds,
                (select coalesce(sum(qty),0) from reports r where r.batch=c.code and not r.voided and r.confirmed) confirmed,
                (select count(*) from reports r where r.batch=c.code and not r.voided and not r.confirmed) pending,
                (select i.passed from inspections i where i.batch=c.code and i.kind='终检'
                    order by i.at desc,i.id desc limit 1) inspected,
                exists(select 1 from recalls r where r.batch=c.code and r.status<>'已排除') recalled
              from windows w left join candidates c on c.line=w.line
            ) s
            """,new {lines=observing.Select(r=>r.Line).ToArray(),starts=observing.Select(r=>r.Opening).ToArray(),
                       release=MesRelease.Version,demo,pilotSeq});
        foreach(var pair in JsonNode.Parse(json)!.AsObject())
            result[pair.Key]=PilotRun.Assess(pair.Value!.AsObject(),"须在放线后新开成品批次").DeepClone();
        return result;
    }

    internal async Task<object> View(Db db) => new {
        plan,admission,proofs=await Proofs(db),enforced=PilotRun.Limit>0,
        allowed=plan.Rows.Where(r=>r.Enabled).Select(r=>r.Line)
    };

    internal async Task<long> Save(Db db,LaunchRequest input,JsonObject facts,string actor,string evidence)
    {
        var cmd=input.Rollout!;
        if(pilotSeq==0) throw new Rule("须先签核试点",409);
        var ids=cmd.Lines;
        var target=facts["lines"]!.AsArray().Select(r=>r!.AsObject()).Where(r=>ids.Contains(r.Int("id"))).ToArray();
        if(target.Length!=ids.Length) throw new Rule("产线不存在或重复");
        var next=plan.Advance(cmd.Action,cmd.Wave,ids,pilot,actor,admission,input.Id,cmd.Batch);
        if(cmd.Action is "放线" or "验收" or "恢复")
        {
            var row=target.Single();
            if(row.Flag("paused") || row.Flag("calling") || row.Num("offline")>0 || (!demo && !row.Flag("usable")))
                throw new Rule("请先核对该线停线、安灯、离线授权及可用终端",409);
            if(cmd.Action=="放线" && row.Num("running")>0 && !demo &&
                !plan.Rows.Any(r=>r.Line==ids[0] && r.Returning))
                throw new Rule("请先核对既有在产工单",409);
        }
        JsonObject? proof=null;
        if(cmd.Action=="验收")
        {
            proof=(await Proofs(db))[ids[0].ToString()]?.AsObject();
            if(proof==null || !proof.Flag("eligible") || (proof["batch"]?["code"]?.ToString()??"")!=cmd.Batch)
                throw new Rule("请刷新核对放线后的成品批次、投料、报工、终检和放行",409);
        }
        var snapshot=new {
            pilotLine=pilot,pilotSeq,admission,command=cmd,rollout=next,
            allowed=next.Rows.Where(r=>r.Enabled).Select(r=>r.Line).ToArray(),
            affected=target,proof,factory=facts.Str("factory"),migration=facts.Num("migration"),
            worker=facts.Flag("worker"),replicas=facts.Flag("replicas")
        };
        var seq=await db.Scalar("""
            insert into launch_history(operation,item,decision,actor,evidence,previous,release,rehearsal,snapshot)
            values(@id,@item,@decision,@actor,@evidence,@revision,@release,@demo,@snapshot::jsonb) returning seq
            """,new{input.Id,input.Item,input.Decision,input.Revision,actor,evidence,release=MesRelease.Version,demo,
                      snapshot=JsonSerializer.Serialize(snapshot,Web)});
        return long.Parse(seq);
    }

    internal static string Validate(LaunchRequest input)
    {
        if(input.Item!=RolloutPlan.Item && input.Rollout==null) return "";
        var op=input.Rollout;
        if(input.Item!=RolloutPlan.Item || op==null || op.Lines==null || op.Lines.Length==0 ||
            op.Batch==null || op.Batch.Length>200 || (op.Action!="验收" && op.Batch!="") ||
            input.Decision!=RolloutPlan.Decision(op.Action))
            throw new Rule("请核对推广动作、产线和验收批号");
        return JsonSerializer.Serialize(op,Web);
    }
}
