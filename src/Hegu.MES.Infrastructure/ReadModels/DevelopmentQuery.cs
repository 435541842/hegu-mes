namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

static class DevelopmentQuery
{
    public static async Task<JsonObject> Read(NpgsqlDataSource source,Staff staff,string section,string query,int page,
        string product,int version,CancellationToken ct)
    {
        if(query.Length>100 || page is <0 or >1000000 || product.Length>80)throw new Rule("请检查查询条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        if(staff.Role=="custom")
        {
            var profile=await ScopedAccess.Load(db,staff);
            if(!profile.Roles.Any(r=>r.Menus.Contains("plm")))throw AccessProfile.Denied();
        }
        else if(staff.Role is not ("admin" or "leader" or "qc" or "viewer"))throw AccessProfile.Denied();
        if(section=="impact")
        {
            var impact=await new Development(db).Impact(product,version);
            await tx.CommitAsync(ct);
            return impact;
        }
        var args=new {q=query.Trim().ToLowerInvariant(),skip=20*page,product,version};
        var sql=section switch
        {
            "designs"=>"""
                select * from plm_catalog where status not in ('已替换','已撤回','已驳回','停用','生效')
                  and strpos(lower(concat_ws(' ',product,name,author,packaging,status)),@q)>0
                order by updated desc,product,version desc
                """,
            "versions"=>"""
                select * from plm_catalog where strpos(lower(concat_ws(' ',product,name,author,packaging,status)),@q)>0
                order by created desc,product,version desc
                """,
            "current"=>"""
                select p.code product,p.name,p.bom,p.rules,c.packaging,c.grams,c.packs,c.process,c.estimate,c.components,
                  c.version,c.revision,c.life,coalesce(c.status,'原有配方') status,
                  (select json_agg(m.code order by m.code) from jsonb_array_elements(c.components) x
                    join plm_materials m on m.code=x->'material'->>'code'
                    where m.kind<>'包材' and (
                       not (to_jsonb(m.allergens) @> (x->'material'->'allergens') and
                            to_jsonb(m.allergens) <@ (x->'material'->'allergens'))
                       or m.kg is distinct from (x->'material'->>'kg')::numeric)) changed
                from products p left join plm_catalog c on c.product=p.code and c.version=(p.rules->>'plmVersion')::int
                 where p.rules->>'wipMaterial' is null and strpos(lower(concat_ws(' ',p.code,p.name,c.packaging,c.status)),@q)>0
                order by c.updated desc nulls last,p.code
                """,
            "materials"=>"""
                select m.* from plm_materials m where strpos(lower(concat_ws(' ',code,name,kind,array_to_string(allergens,' '))),@q)>0 order by code
                """,
            "facts"=>"""
                select f.*,e.actor,e.note,e.at from plm_facts f join events e on e.id=f.operation
                where strpos(lower(concat_ws(' ',material,evidence,array_to_string(allergens,' '))),@q)>0
                order by e.at desc,material,version desc
                """,
            "history"=>"""
                select h.*,e.actor,e.at,e.action,e.note from plm_steps h join events e on e.id=h.operation
                 where (@product='' or h.product=@product and h.version=@version)
                  and strpos(lower(concat_ws(' ',h.product,h.status,h.trial,e.actor)),@q)>0
                 order by e.at desc,h.product,h.version desc,h.revision desc
                """,
            "batches"=>"""
                select b.code,b.wo,b.started,b.qty,b.state,b.product,b.bom,b.rules->>'plmVersion' version,
                  b.rules->>'packRevision' packaging,b.rules->'allergens' allergens,o.line
                from batches b join orders o on b.wo=o.code where b.rules ? 'plmVersion'
                  and strpos(lower(concat_ws(' ',b.product,b.wo,b.code,b.rules->>'packRevision')),@q)>0
                order by b.started desc,b.code
                """,
            _=>throw new Rule("未知研发视图")
        };
        var result=await db.Get("select coalesce(json_agg(x),'[]') as rows from ("+sql+" limit 21 offset @skip) x",args);
        var rows=result["rows"]!.AsArray();
        result["more"]=rows.Count>20;
        if(rows.Count>20)rows.RemoveAt(20);
        result["stats"]=await db.Get("""
          select count(*) filter(where status in ('研发中','试制失败','试制通过')) trials,
            count(*) filter(where status='待审批') reviews,count(*) filter(where status='待转产') ready,
            count(*) filter(where status='生效') active from plm_catalog
          """);
        await tx.CommitAsync(ct);
        return result;
    }
}
