namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

// Equipment registration counts are evidence for the operator, not a physical connectivity test.
static class CutoverFacts
{
    internal const string Columns="""
        (select count(*) from transfers where kind='业务导入' and status in ('排队中','处理中')) imports,
        (select count(*) from allocations a where reserved>0 and not exists(
            select 1 from grants g where g.active and g.allocation=a.id)) orphaned,
        (select to_jsonb(s) from (
            select admin_required,remote_required,
                (select count(*) from users where enabled and role_key='admin') admins,
                (select count(*) from users join identity_factors using(login)
                    where enabled and role_key='admin' and protected_key is not null) enrolled
            from identity_policy where id=1) s) security,
        (select coalesce(jsonb_agg(x order by id),'[]') from (
            select l.id,l.name,
                exists(select 1 from line_cases c where c.line=l.id and c.resumed is null) paused,
                exists(select 1 from andon_calls c where c.line=l.id and c.closed is null) calling,
                (select count(*) from orders o where o.line=l.id and o.state='生产中') running,
                (select count(*) from grants g join allocations a on a.id=g.allocation
                    join batches b on b.code=a.batch join orders o on o.code=b.wo
                    where o.line=l.id and g.active) offline,
                (select count(*) from terminals t where t.line=l.id and t.active) paired,
                (select count(*) from device_faults f where f.line=l.id and f.closed is null) faults,
                exists(select from terminals t where t.line=l.id and t.active and t.proof is not null
                    and t.terminal is not null and not exists(select from device_faults f
                        where f.line=l.id and f.device=t.device and f.closed is null)) usable,
                (select count(*) from printers p where p.available and
                  (p.exclusive_line is null or p.exclusive_line=l.id) and
                  p.name in (coalesce(l.config->>'printer','包装区 01'),coalesce(l.config->>'backup','包装区 02'))) printers
            from lines l) x) lines
        """;

    internal static string[] Evaluate(JsonObject facts,int line,string[] existing,bool demo)
    {
        var recovery=RecoveryHealth.Load();
        facts["recovery"]=new JsonObject {
            ["enabled"]=recovery.Enabled, ["rpo"]=recovery.RpoMinutes, ["rto"]=recovery.RtoMinutes,
            ["age"]=recovery.AgeSeconds, ["seconds"]=recovery.Drill?.Last?.Seconds,
            ["ok"]=recovery.Enabled && recovery.Issues.Length==0
        };
        var selected=facts["lines"]!.AsArray().FirstOrDefault(x=>x!.AsObject().Int("id")==line);
        facts["pilotLine"]=line;
        facts["scope"]=selected?.DeepClone();
        List<string> risks=[..existing];
        if(line!=0 && selected==null)risks.Add("已选试点产线不存在");
        if(!demo && selected!=null && !selected.AsObject().Flag("usable"))
            risks.Add("试点产线缺少可用的已配对终端");
        if(facts.Num("imports")>0)risks.Add("业务导入尚未结束");
        if(facts.Num("orphaned")>0)risks.Add("线边预留库存缺少有效离线授权");
        if(recovery.Issues.Length>0)risks.Add("容灾恢复保障异常");
        return risks.ToArray();
    }

    internal static async Task<int> Overdue(Db db,bool demo)
    {
        var row=await db.Get("""
            with latest as (
                select distinct on(item) item,decision,owner,due from launch_history
                where release=@release and rehearsal=@demo order by item,seq desc
            )
            select count(*) n from latest where decision in ('整改','提交复验','复验退回')
                and (due<=statement_timestamp() or due is null or
                  (not (@demo and owner='admin') and not exists(
                    select from users where login=latest.owner and role_key='admin' and enabled)))
            """,new{release=MesRelease.Version,demo});
        return (int)row.Num("n");
    }
}
