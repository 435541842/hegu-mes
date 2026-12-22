namespace Hegu.MES.Infrastructure;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;

sealed class Development(Db db):IDevelopment
{
    static readonly JsonSerializerOptions Wire=new(JsonSerializerDefaults.Web);
    static string Json<T>(T value)=>JsonSerializer.Serialize(value,Wire);
    Task Lock(string product)=>db.Exec("select pg_advisory_xact_lock(hashtextextended(@product,27001))",new {product});

    public async Task ReserveCode(string product)
    {
        await Lock(product);
        if(await db.Exists("select 1 from plm_designs where product=@product",new {product}))
            throw new Rule("此编码已由配方研发管理，请通过试制与转产流程发布",409);
    }

    public async Task EnsureAvailable(string product)
    {
        if(await db.Scalar("select rules->>'plmStopped' from products where code=@product for share",new {product})=="true")
            throw new Rule("产品已停用，禁止新接单、排产或开工");
    }

    // Both initial opening and split use the actual batch version, even after a new release.
    public async Task CheckBatch(string batch)
    {
        var row=await db.Get("""
            select d.components from batches b join plm_designs d
             on d.product=b.product and d.version=(b.rules->>'plmVersion')::int
            where b.code=@batch
            """,new {batch});
        var lines=row["components"]!.Deserialize<DesignLine[]>(Wire)!;
        var current=await Materials(lines.Select(l=>l.Material.Code).ToArray());
        foreach(var l in lines.Where(l=>l.Material.Kind!="包材"))
        {
            var old=l.Material;
            var now=current[old.Code];
            if(old.Kg!=now.Kg || old.Allergens==null || now.Allergens==null ||
               !old.Allergens.ToHashSet(StringComparer.Ordinal).SetEquals(now.Allergens))
                throw new Rule(old.Code+" 的净重或过敏原声明已变更，请复核并重新转产",409);
        }
    }

    public async Task SaveFacts(FoodFactsRequest r,Nutrition facts)
    {
        if(!await db.Exists("select 1 from materials where code=@material and kind<>'包材' for update",new {r.Material}))
            throw new Rule("请选择已建档食品原料或半成品");
        if(await db.Exec("""
          insert into plm_facts(material,version,nutrients,allergens,evidence,operation)
          select @material,@version+1,@facts::jsonb,@allergens,@evidence,@id
          where @version=(select coalesce(max(version),0) from plm_facts where material=@material)
          """,new {r.Material,r.Version,facts=Json(facts),r.Allergens,r.Evidence,r.Id})!=1)
            throw new Rule("资料版本已变化，请刷新",409);
    }
    async Task<Dictionary<string,DesignMaterial>> Materials(string[] codes)
    {
        await db.Exec("select code from materials where code=any(@codes) order by code for share",new {codes});
        var data=await db.Scalar("select coalesce(json_agg(m),'[]')::text from plm_materials m where code=any(@codes)",new {codes});
        return JsonSerializer.Deserialize<DesignMaterial[]>(data,Wire)!.ToDictionary(x=>x.Code);
    }
    Task<JsonObject?> Master(string product)=>
        db.One("select name,bom,rules from products where code=@product for update",new {product});

    public async Task<(int,FormulaEstimate)> Create(DesignRequest r)
    {
        await Lock(r.Product);
        var master=await Master(r.Product);
        if(master!=null && (master.Str("name")!=r.Name || master["rules"]?["wipMaterial"]!=null))
            throw new Rule("现有成品请沿用原名称，半成品产出配方在原模块维护");
        var old=master?["bom"]?.Deserialize<string[]>()??[];
        var codes=r.Parts.Select(p=>p.Material).ToArray();
        var materials=await Materials(codes.Union(old).ToArray());
        var replacements=new HashSet<string>();
        var lines=r.Parts.Select(p=>
        {
            if(!materials.TryGetValue(p.Material,out var m))throw new Rule("物料未建档 "+p.Material);
            if(!string.IsNullOrEmpty(p.Replaces) &&
                (!old.Contains(p.Replaces) || codes.Contains(p.Replaces) || old.Contains(p.Material) ||
                 !replacements.Add(p.Replaces) || materials[p.Replaces].Kind!=m.Kind))
                throw new Rule("替代须一对一，原编码来自现行配方且已移除，新编码须同类别");
            return new DesignLine(m,p.Rate,p.Replaces);
        }).ToArray();
        var estimate=FormulaEstimate.Calculate(lines,r.Packs,r.Grams,r.Processing!.Value);
        var version=int.Parse(await db.Scalar("select coalesce(max(version),0)+1 from plm_designs where product=@product",new {r.Product}));
        var args=new {r.Product,version,r.Name,r.Packaging,r.Packs,r.Grams,r.Life,r.Process,
            previous=master?.ToJsonString(),components=Json(lines),estimate=Json(estimate),r.Id};
        await db.Exec("""
            insert into plm_designs(product,version,name,packaging,packs,grams,life,process,previous,components,estimate,operation)
            values(@product,@version,@name,@packaging,@packs,@grams,@life,@process,@previous::jsonb,@components::jsonb,@estimate::jsonb,@id)
            """,args);
        await db.Exec("insert into plm_steps(product,version,revision,status,operation) values(@product,@version,1,'研发中',@id)",args);
        return (version,estimate);
    }

    internal async Task<JsonObject> Impact(string product,int version)
    {
        var impact=await db.Get("""
          select c.product,c.version,c.revision,c.status,c.previous->'rules'->'allergens' prior_allergens,c.previous->'rules'->>'packRevision' prior_pack,
            (select jsonb_build_object('trial',t.trial,'input',t.input_kg,'output',t.output_kg,'note',e.note,'actor',e.actor)
             from plm_steps t join events e on t.operation=e.id where t.product=c.product and t.version=c.version and t.trial is not null
             order by revision desc limit 1) last_trial,
            (c.previous is not distinct from (select to_jsonb(p) from (select name,bom,rules from products where code=c.product) p)) aligned,
            (select count(*) from orders where product=c.product and state='待开工') pending,
            (select count(*) from orders where product=c.product and state='生产中') running,
            (select coalesce(sum(remaining+exchange_due),0) from sale_totals where product=c.product and not cancelled) sales,
            (select coalesce(sum(qty-shipped),0) from batches where product=c.product and state='已放行') stock,
            (select coalesce(jsonb_object_agg(stage,version),'{}') from q_current
                 where item=c.product and stage in ('IPQC','FQC') and enabled) quality,
            (select coalesce(jsonb_agg(code order by code),'[]') from
             (select code from orders where product=c.product and state in ('待开工','生产中') order by code limit 20) jobs) jobs,
            (select coalesce(jsonb_agg(x order by x.code),'[]') from (
                select code,kind,name,price,kg,m.version profile,unit,
                 (c.previous->'rules'->'rates'->>code)::numeric old_rate,
                 (part->>'rate')::numeric new_rate,part->>'replaces' replaces
                from plm_materials m left join jsonb_array_elements(c.components) part on part->'material'->>'code'=m.code
                where part is not null or (c.previous->'bom') ? m.code
            ) x) changes
          from plm_catalog c where c.product=@product and c.version=@version
          """,new {product,version});
        impact["token"]=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(impact.ToJsonString())));
        return impact;
    }

    async Task ValidateInputs(DesignLine[] lines,FormulaEstimate estimate)
    {
        if(estimate.Missing.Length!=0)throw new Rule("先补齐资料再复制为新版本："+string.Join("、",estimate.Missing));
        var current=await Materials(lines.Select(l=>l.Material.Code).ToArray());
        foreach(var l in lines)
        {
            var m=l.Material;
            if(!current.TryGetValue(m.Code,out var now)||m.Kg!=now.Kg||m.Version!=now.Version)
                throw new Rule(m.Code+" 的净重、营养或过敏原资料已变，请复制新版本重新试制",409);
        }
    }

    public async Task<string> Advance(DesignActionRequest r,string action,string actor)
    {
        await Lock(r.Product);
        var args=new {r.Product,r.Version,r.Revision,actor};
        var design=await db.Get("""
          select c.*,exists(select 1 from plm_steps h join events e on e.id=h.operation
             where h.product=c.product and h.version=c.version and e.action='plmSubmit' and e.actor=@actor) submitted
          from plm_catalog c where c.product=@product and c.version=@version and c.revision=@revision
          """,args);
        var status=DesignWorkflow.Next(design.Str("status"),action,r.Decision,design.Str("author")==actor||design.Flag("submitted"));
        var lines=design["components"]!.Deserialize<DesignLine[]>(Wire)!;
        var estimate=design["estimate"]!.Deserialize<FormulaEstimate>(Wire)!;
        JsonObject? impact=null;
        if(action is "plmRelease" or "plmRetire")
        {
            var master=await Master(r.Product);
            if(action=="plmRelease")await ValidateInputs(lines,estimate);
            impact=await Impact(r.Product,r.Version);
            if(impact.Str("token")!=r.Token)throw new Rule("影响范围已变，请重新核对后确认",409);
            if(action=="plmRetire")
            {
                if(impact.Num("pending")>0||impact.Num("running")>0||impact.Num("sales")>0)
                    throw new Rule("仍有待开工、在制工单或未交销售，请先处理");
                if(await db.Exec("""
                    update products set rules=rules||'{"plmStopped":true}'::jsonb
                    where code=@product and rules->>'plmVersion'=@version::text
                    """,args)!=1)throw new Rule("此版本已失效",409);
            }
            else
            {
                if(!impact.Flag("aligned"))throw new Rule("生效配方已经改变，请按新基准重新建版",409);
                await Publish(r,design,master,lines,estimate);
            }
        }
        else if(action=="plmSubmit" || action=="plmReview" && r.Decision=="通过")
            await ValidateInputs(lines,estimate);
        if(await db.Exec("""
          insert into plm_steps(product,version,revision,status,operation,trial,input_kg,output_kg,impact)
            values(@product,@version,@revision+1,@status,@id,@trial,@inputKg,@outputKg,@impact::jsonb)
            on conflict do nothing
          """,new {r.Product,r.Version,r.Revision,status,r.Id,r.Trial,r.InputKg,r.OutputKg,impact=impact?.ToJsonString()})!=1)
            throw new Rule("试制批号重复或版本已更新",409);
        return status;
    }
    async Task Publish(DesignActionRequest r,JsonObject design,JsonObject? master,DesignLine[] lines,FormulaEstimate estimate)
    {
        var rules=master?["rules"]?.DeepClone().AsObject()??new JsonObject{["mode"]="手动",["strict"]=false,["limit"]=0};
        if(rules["plmVersion"]!=null)
        {
            var changed=design.Str("packaging")!=rules.Str("packRevision");
            var old=master!["bom"]!.Deserialize<string[]>()!;
            var mats=await Materials(old);
            var previousPack=old.Where(code=>mats[code].Kind=="包材").Order().ToArray();
            var newPack=lines.Where(l=>l.Material.Kind=="包材").Select(l=>l.Material.Code).Order().ToArray();
            if(!changed && (rules.Num("grams")!=design.Num("grams")||rules.Num("packs")!=design.Num("packs")||
                !previousPack.SequenceEqual(newPack)||newPack.Any(code=>rules["rates"]![code]!.GetValue<decimal>()!=lines.Single(l=>l.Material.Code==code).Rate)))
                throw new Rule("包装规格、编码或用量变化时请更新包装版号");
            await db.Exec("""
                insert into plm_steps(product,version,revision,status,operation)
                select product,version,revision+1,'已替换',@id from plm_catalog where product=@product and status='生效'
                """,new {r.Product,r.Id});
        }
        rules["plmVersion"]=r.Version;
        rules["plmStopped"]=false;
        rules["caseKg"]=estimate.CaseKg;
        rules["packRevision"]=design.Str("packaging");
        rules["grams"]=design.Num("grams");
        rules["packs"]=design.Int("packs");
        rules["lifeDays"]=design.Int("life");
        rules["allergens"]=JsonSerializer.SerializeToNode(estimate.Allergens);
        rules["rates"]=JsonSerializer.SerializeToNode(lines.ToDictionary(l=>l.Material.Code,l=>l.Rate));
        await db.Exec("""
            insert into products(code,name,bom,rules) values(@product,@name,@bom,@rules::jsonb)
            on conflict(code) do update set bom=excluded.bom,rules=excluded.rules
            """,new {r.Product,name=design.Str("name"),bom=lines.Select(l=>l.Material.Code).ToArray(),rules=rules.ToJsonString()});
    }
}
