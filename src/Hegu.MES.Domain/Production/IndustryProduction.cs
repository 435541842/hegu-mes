namespace Hegu.MES.Domain;

public sealed record FormulaPart(string Material,string Unit,decimal Rate,decimal Kg);
public sealed record Dose(string Material,string Unit,decimal Quantity,decimal MassKg,decimal Percent);

public static class IndustryProduction
{
    public static void Validate(string industry,ProcessRoute route)
    {
        string[] required=industry switch {
            "cosmetics"=>["配制","乳化","均质","静置","灌装"],
            "household"=>["调配","灌装"],
            _=>throw new Rule("不支持的生产行业")
        };
        var names=route.Steps.Select(s=>s.Name).ToArray();
        if(!names.Where(required.Contains).SequenceEqual(required))
            throw new Rule("请按顺序设置工序 "+string.Join(" → ",required));
        var fill=Array.IndexOf(names,"灌装");
        if(!route.Steps.Take(fill).Any(s=>s.Feed) || route.Steps.Take(fill).Any(s=>s.Report)
           || route.Steps.Skip(fill).Any(s=>s.Feed) || !route.Steps.Skip(fill).Any(s=>s.Report))
            throw new Rule("灌装前仅允许投料和加工，灌装起仅允许加工和报工，投料及报工各至少一道");
    }

    public static Dose[] Scale(FormulaPart[] parts,int units)
    {
        if(parts.Length==0 || parts.Any(p=>p.Rate<=0 || p.Kg<=0 || p.Rate>10000000 || p.Kg>10000000))
            throw new Rule("请先维护全部非包材的标准用量和单位净重");
        if(units is <1 or >10000000)throw new Rule("请填写本批计划产量");
        var total=parts.Sum(p=>p.Rate*p.Kg);
        return parts.Select(p=>{
            var amount=p.Rate*units;
            if(amount>10000000 || decimal.Round(amount,3)!=amount)
                throw new Rule($"{p.Material} 目标超限或超过库存三位小数精度，请调整批量");
            return new Dose(p.Material,p.Unit,amount,amount*p.Kg,decimal.Round(p.Rate*p.Kg/total*100,6));
        }).ToArray();
    }
}

public sealed record IndustryProgress(bool Cleared,bool First,string Bulk,string Final)
{
    public void RequireBulk()
    {
        if(!Cleared || Bulk!="终审通过")throw new Rule("请先完成清场与料体检验、复核和终审",409);
    }

    public void Guard(string action,bool feedOpen)
    {
        if(action is "inspect" or "recheck" or "remedy")throw new Rule("本批请使用行业生产和专项质检",409);
        if(action is "undoFeed" or "remainder" or "correct" or "reconcile" && !feedOpen)
            throw new Rule("已离开投料工序，禁止变更本批配料",409);
        if(action is "wmsPick" or "wmsTask")action="ship";
        if(action is "report" or "confirm" or "adjustReport" or "pack" or "label" or "print" or "close" or "split" or "stock" or "release" or "ship")
        {
            RequireBulk();
            if(!First)throw new Rule("请先完成灌装首件确认",409);
            if(Final is "隔离" or "已拒绝" || action is "release" or "ship" && Final!="终审通过")
                throw new Rule("成品检验或跟踪项未通过，请核对专项质检",409);
        }
    }
}
