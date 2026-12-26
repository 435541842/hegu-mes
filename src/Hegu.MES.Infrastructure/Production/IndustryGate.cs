namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;

static class IndustryGate
{
    static readonly JsonSerializerOptions Web=JsonSerializerOptions.Web;

    public static async Task<JsonObject> Plan(Db db,bool demo,int line,string product,string industry)
    {
        if(industry=="food")return new();
        if(industry is not ("cosmetics" or "household"))throw new Rule("请选择行业");
        var row=await db.Get("""
            select r.operation route,r.version route_version,r.route steps,r.recipe=sop_recipe(p.bom,p.rules) matches,
              h.operation bulk,h.version bulk_version,g.operation final,g.version final_version,
              (select jsonb_agg(jsonb_build_object('material',m.code,'unit',m.unit,'kg',coalesce(m.kg,0),
                'rate',coalesce((p.rules->'rates'->>m.code)::numeric,0)) order by m.code)
                from materials m where m.code=any(p.bom) and m.kind<>'包材') parts
            from products p
            left join lateral (select * from process_versions where line=@line and product=p.code and action='发布'
                order by revision desc limit 1) r on not r.retire
            left join lab_live h on h.rehearsal=@demo and h.industry=@industry and h.item=p.code and h.stage='半成品' and not h.retire
            left join lab_live g on g.rehearsal=@demo and g.industry=@industry and g.item=p.code and g.stage='成品' and not g.retire
            where p.code=@product and not (p.rules ? 'wipMaterial')
            """,new {demo,line,product,industry});
        if(!row.Flag("matches") || row["bulk"]==null || row["final"]==null)
            throw new Rule("需发布匹配当前配方的工艺路线及本产品的半成品、成品两套行业标准",409);
        IndustryProduction.Validate(industry,row["steps"]!.Deserialize<ProcessRoute>(Web)!);
        var parts=row["parts"]?.Deserialize<FormulaPart[]>(Web)??[];
        if(parts.Length==0 || parts.Any(x=>x.Kg<=0 || x.Rate<=0))
            throw new Rule("请先维护原料标准用量及单位净重");
        row.Remove("matches");
        row.Remove("steps");
        return row;
    }

    // The shared line lock from ProcessGate.Bind is held until the batch commits.
    public static async Task Bind(Db db,string batch)
    {
        var demo=Environment.GetEnvironmentVariable("MES_DEMO")=="1";
        var row=await db.One("""
            select d.*,b.unit_weights,b.rules ? 'wipMaterial' wip,k.publication
            from batches b join orders o on b.wo=o.code
            join industry_versions d on d.line=o.line and d.product=b.product
            left join process_bindings k on k.batch=b.code
            where b.code=@batch and d.rehearsal=@demo and d.action='发布' order by d.revision desc limit 1
            """,new {batch,demo});
        if(row==null || row.Str("industry")=="food")return;
        var plan=await Plan(db,demo,row.Int("line"),row.Str("product"),row.Str("industry"));
        if(row.Flag("wip") || !JsonNode.DeepEquals(row["plan"],plan) || row.Str("publication")!=plan.Str("route")
           || plan["parts"]!.Deserialize<FormulaPart[]>(Web)!.Any(x=>row["unit_weights"]?[x.Material]?.GetValue<decimal>()!=x.Kg))
            throw new Rule("路线、检验标准或原料净重变化，请重新审批行业方案",409);
        await db.Exec("insert into industry_batches(batch,publication,bulk) values(@batch,@id,'LT-'||@batch)",
            new{batch,id=Guid.Parse(row.Str("operation"))});
    }

    public static IndustryProgress Progress(JsonObject row)=>new(row.Str("vessel")!="",row.Flag("first_ok"),
        row.Str("bulk_phase"),row.Str("final_phase"));

    public static async Task Step(Db db,string batch,ProcessStep stage,string action,bool lastFeed,bool filling)
    {
        var row=await db.One("select * from industry_current where batch=@batch",new {batch});
        if(row==null)return;
        var progress=Progress(row);
        if(!progress.Cleared)throw new Rule("请先完成清洁消毒、清场和容器确认",409);
        if(filling)
        {
            progress.RequireBulk();
            if(action=="完成" && !progress.First)throw new Rule("请先完成灌装首件确认",409);
        }
        if(action=="完成" && stage.Feed && lastFeed && await db.Exists("""
            select 1 from batch_usage u join industry_logs l on l.batch=u.batch and l.action='清场'
            cross join lateral jsonb_array_elements(l.targets->'doses') t
            where u.batch=@batch and u.material=t->>'material' and u.net<>(t->>'quantity')::numeric
            """,new {batch}))throw new Rule("净投料与批量换算目标不一致，请先核账纠正",409);
    }
}
