namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;
using System.Text.Json;

static class QualityQuery
{
    public static async Task<JsonObject> Read(NpgsqlDataSource source,Staff staff,string menu,string section,string query,int page,CancellationToken ct)
    {
        if(query.Length>100 || page is <0 or >1000000)throw new Rule("请检查查询条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        AccessProfile? profile=null;
        if(staff.Role=="custom")
        {
            profile=await ScopedAccess.Load(db,staff);
            if(!profile.Roles.Any(r=>r.Menus.Contains(menu)))throw AccessProfile.Denied();
        }
        else if(staff.Role is not ("admin" or "leader" or "viewer" or "qc"))throw AccessProfile.Denied();
        var args=new {allrows=profile==null,lines=profile?.Lines??[],zones=profile?.Zones??[],q=query.ToLowerInvariant().Trim(),skip=page*20};
        const string board="""
            with scoped as (select * from q_board where (@allrows or line=any(@lines) or zone=any(@zones))
               and (strpos(lower(concat_ws(' ',stage,target,item,wo,supplier,status)),@q)>0
                 or exists(select 1 from q_cases c join q_results o on c.observation=o.operation
                    where o.stage=q_board.stage and o.target=q_board.target and strpos(lower(c.issue),@q)>0)))
            
            """;
        var sql=(menu,section) switch
        {
            ("qstandards","current" or "versions")=>"""
                select s.*,e.actor,e.at,e.note from 
                """+(section=="current"?" q_current ":" q_specs ")+"""
                s join events e on e.id=s.operation where strpos(lower(concat_ws(' ',s.stage,s.item)),@q)>0
                order by e.at desc,s.operation
                """,
            ("qms","tasks")=>board+"""
                select * from scoped order by status in ('待检','待复检') desc,created desc,stage,target
                """,
            ("qms","records")=>board+"""
                select b.*,r.readings,r.defects,r.passed,e.actor,e.at,e.note,c.issue from scoped b join q_results r using(stage,target)
                 join events e on e.id=r.operation left join q_cases c on c.observation=r.operation
                order by e.at desc,r.operation
                """,
            ("qms","cases")=>board+"""
                select b.*,c.*,r.defects,r.readings,e.actor,e.at,e.note,p.actor proposer,a.actor approver,
                  x.actor executor,v.actor verifier,p.note proposal_note,a.note approval_note,x.note execution_note,v.note verification_note,
                  c.due<(now() at time zone 'Asia/Shanghai')::date and c.verification is null overdue
                from scoped b join q_results r using(stage,target) join q_cases c on c.observation=r.operation
                 join events e on e.id=r.operation left join events p on p.id=c.proposal left join events a on a.id=c.approval
                 left join events x on x.id=c.execution left join events v on v.id=c.verification
                order by c.verification is null desc,e.at desc,c.issue
                """,
            ("qms","samples")=>board+"""
                select b.target,b.item,b.line,h.sample,h.released,s.due,s.disposal,e.actor,e.note,
                  s.due-(now() at time zone 'Asia/Shanghai')::date remaining
                from scoped b join q_samples s on s.target=b.target join batches h on s.target=h.code
                 left join events e on e.id=s.disposal where b.stage='FQC' order by s.disposal is null desc,s.due,b.target
                """,
            ("qanalysis","vendors")=>"""
                select supplier,count(*) batches,count(*) filter(where verdict='合格') passed,
                  round(100.0*count(*) filter(where verdict='合格')/count(*),2) score
                 from incoming_lots i join lots l on i.lot=l.code where verdict in ('合格','不合格')
                  and strpos(lower(supplier),@q)>0 group by supplier order by score,supplier
                """,
            ("qanalysis","loss")=>board+"""
                select stage,item,count(*) inspections,count(c.issue) failures,
                  count(c.issue) filter(where c.verification is null) pending,coalesce(sum(cost),0) loss,
                  coalesce(sum(cost) filter(where plan='返工'),0) rework,coalesce(sum(cost) filter(where plan='报废'),0) scrap,
                  coalesce(sum(cost) filter(where plan='退货'),0) returns
                from scoped b join q_results r using(stage,target) left join q_cases c on c.observation=r.operation
                group by stage,item order by loss desc,failures desc,stage,item
                """,
            ("qanalysis","spc")=>"""
                select s.stage,s.item,s.version,t.test,json_agg(z.value order by z.at,z.operation) points,
                 json_agg(z.target order by z.at,z.operation) targets
                from q_specs s cross join lateral jsonb_array_elements(s.tests) with ordinality t(test,idx)
                cross join lateral (
                  select e.at,r.operation,r.target,(select avg((v->>((t.idx-1)::int))::numeric) from jsonb_array_elements(r.readings) v) as value
                  from q_tasks b join q_results r using(stage,target) join events e on e.id=r.operation
                  where b.stage=s.stage and b.item=s.item and b.version=s.version
                  order by e.at desc,r.operation desc limit 30
                ) z where strpos(lower(concat_ws(' ',s.stage,s.item,t.test->>'name')),@q)>0
                group by s.stage,s.item,s.version,t.test order by max(z.at) desc,s.stage,s.item,s.version,t.test
                """,
            _=>throw new Rule("无效质量视图")
        };
        var result=await db.Get("select coalesce(json_agg(x),'[]') as rows from ("+sql+" limit 21 offset @skip) x",args);
        var rows=result["rows"]!.AsArray();
        result["more"]=rows.Count>20;
        if(rows.Count>20)rows.RemoveAt(20);
        if(section=="spc")
            foreach(var row in rows)
                row!["band"]=JsonSerializer.SerializeToNode(ControlBand.Calculate(row["points"]!.Deserialize<decimal[]>()!),new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if(menu=="qms")
            result["stats"]=await db.Get("""
             select count(*) filter(where status in ('待检','待复检') and (stage<>'FQC' or physical<>'生产中')) waiting,
              count(*) filter(where status not in ('待检','合格','报废','退货')) held,
              count(*) filter(where s.disposal is null and s.due<=(now() at time zone 'Asia/Shanghai')::date+7) due
             from q_board b left join q_samples s on s.target=b.target and b.stage='FQC'
             where @allrows or line=any(@lines) or zone=any(@zones)
             """,args);
        await tx.CommitAsync(ct);
        return result;
    }
}
