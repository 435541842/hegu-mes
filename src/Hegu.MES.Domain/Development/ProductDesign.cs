namespace Hegu.MES.Domain;

public record Nutrition(decimal Energy,decimal Protein,decimal Fat,decimal Carbs,decimal Sodium)
{
    public void Validate()
    {
        if(Energy is <0 or >10000 || Sodium is <0 or >100000 || Protein is <0 or >100 ||
            Carbs is <0 or >100 || Fat is <0 or >100 || Protein+Fat+Carbs>100 ||
            new[]{Energy,Protein,Fat,Carbs,Sodium}.Any(x=>decimal.Round(x,4)!=x))
            throw new Rule("请核对每 100 g 营养数据，三大营养素合计最多 100 g，保留四位小数以内");
    }
}
public record DesignMaterial(string Code,string Name,string Kind,string Unit,decimal? Kg,int? Version,
    Nutrition? Nutrients,string[]? Allergens,string? Evidence,decimal? Price,int? Price_Version);
public record DesignLine(DesignMaterial Material,decimal Rate,string? Replaces);
public record FormulaEstimate(decimal CaseKg,decimal? FoodKg,decimal? MaterialCost,decimal? TotalCost,
    decimal Processing,Nutrition? Nutrition,string[] Allergens,string[] Missing)
{
    public static FormulaEstimate Calculate(DesignLine[] lines,int packs,decimal grams,decimal processing)
    {
        if(packs is <1 or >100000 || grams is <=0 or >1000000 || decimal.Round(grams,3)!=grams ||
           packs*grams>1000000000 || processing is <0 or >10000000 || decimal.Round(processing,2)!=processing)
            throw new Rule("请核对每箱件数、单件克重及每箱加工费");
        if(lines.Length is <1 or >60 || lines.Select(l=>l.Material.Code).Distinct().Count()!=lines.Length ||
           lines.Any(l=>l.Rate is <=0 or >10000000 || decimal.Round(l.Rate,6)!=l.Rate))
            throw new Rule("每个物料编码只能出现一次，标准用量须为正数且不超过六位小数");
        var foods=lines.Where(l=>l.Material.Kind!="包材").ToArray();
        if(foods.Length==0)throw new Rule("成品配方至少需要一种食品物料");
        var missing=new List<string>();
        foreach(var l in lines)
        {
            var m=l.Material;
            if(m.Price==null)missing.Add(m.Code+" 标准价");
            if(m.Kind=="包材")continue;
            if(m.Kg is null or <=0)missing.Add(m.Code+" 单位净重");
            if(m.Nutrients==null || m.Allergens==null)missing.Add(m.Code+" 营养及过敏原资料");
        }
        var kg=packs*grams/1000m;
        decimal? cost=lines.All(l=>l.Material.Price!=null)
            ? decimal.Round(lines.Sum(l=>l.Rate*l.Material.Price!.Value),4,MidpointRounding.AwayFromZero):null;
        decimal? food=foods.All(l=>l.Material.Kg>0)?foods.Sum(l=>l.Rate*l.Material.Kg!.Value):null;
        decimal Per100(Func<Nutrition,decimal> value)=>decimal.Round(
            foods.Sum(l=>l.Rate*l.Material.Kg!.Value*value(l.Material.Nutrients!))/kg,4,MidpointRounding.AwayFromZero);
        var nutrition=food!=null && foods.All(l=>l.Material.Nutrients!=null)
            ?new Nutrition(Per100(v=>v.Energy),Per100(v=>v.Protein),Per100(v=>v.Fat),Per100(v=>v.Carbs),Per100(v=>v.Sodium)):null;
        if(nutrition!=null && nutrition.Protein+nutrition.Fat+nutrition.Carbs>100.001m)
            missing.Add("营养估算异常，请复核出成量与原料数据");
        var allergens=foods.SelectMany(l=>l.Material.Allergens??[]).Distinct().Order(StringComparer.Ordinal).ToArray();
        return new(kg,food,cost,cost+processing,processing,nutrition,allergens,missing.ToArray());
    }
}

public static class DesignWorkflow
{
    public static string Next(string status,string action,string? decision,bool samePerson)
    {
        if(action=="plmReview" && samePerson)throw new Rule("配方创建人及提交人不能自行审批",403);
        return (status,action,decision) switch
        {
            ("研发中" or "试制失败" or "试制通过","plmTrial","通过")=>"试制通过",
            ("研发中" or "试制失败" or "试制通过","plmTrial","失败")=>"试制失败",
            ("试制通过","plmSubmit",_)=>"待审批",
            ("待审批","plmReview","通过")=>"待转产",
            ("待审批","plmReview","驳回")=>"已驳回",
            ("待转产","plmRelease",_)=>"生效",
            ("生效","plmRetire",_)=>"停用",
            ("研发中" or "试制失败" or "试制通过" or "待审批" or "待转产","plmWithdraw",_)=>"已撤回",
            _=>throw new Rule("配方状态或操作不匹配，请刷新",409)
        };
    }
}
