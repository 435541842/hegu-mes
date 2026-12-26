namespace Hegu.MES.Domain;

using System.Globalization;

public sealed record LabPoint(string Category,string Name,string Method,string Unit,decimal? Low,decimal? High,
    string Expected,int Day,bool Blocking)
{
    public bool Evaluate(string value)
    {
        if(!LabProtocol.Text(value,80))throw new Rule("请填写实测值或检验结论");
        if(Expected!="")return value==Expected;
        var number=LabProtocol.Number(value);
        return number>=Low && number<=High;
    }
}

public sealed record LabProtocol(string Basis,int KeepDays,LabPoint[] Points)
{
    public static string[] Stages=>["原料","半成品","成品","包材"];
    public static string[] Categories=>["理化","微生物","感官","包材相容性","稳定性","灌装核验","清洁消毒","其他"];

    public static bool Text(string? s,int max)=>!string.IsNullOrWhiteSpace(s) && s.Length<=max &&
        s==s.Trim() && !s.Any(char.IsControl);

    public static decimal Number(string s)
    {
        if(!Text(s,18) || s.EndsWith('.') || s.StartsWith('.') ||
            !decimal.TryParse(s,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value) ||
            value is <-1000000000 or >1000000000 || decimal.Round(value,6)!=value)
            throw new Rule("数值绝对值不得超过十亿，最多六位小数");
        return value;
    }

    public void Validate()
    {
        if(!Text(Basis,150) || KeepDays is <1 or >3650 || Points is not {Length:>=1 and <=40})
            throw new Rule("请核对标准依据、留样天数（1 至 3650）及检验项目（1 至 40）");
        var seen=new HashSet<(string,string,int)>();
        foreach(var p in Points)
        {
            if(!Categories.Contains(p.Category) || !Text(p.Name,40) || !Text(p.Method,100) ||
               !seen.Add((p.Category,p.Name,p.Day)))throw new Rule("请核对分类、名称、方法及重复时间点");
            if(p.Day<0 || p.Day>KeepDays || p.Category!="稳定性" && (p.Day!=0 || !p.Blocking))
                throw new Rule("仅稳定性考察可延后或设为跟踪项，时间点不得超过留样期限");
            var valid=p.Expected==""
                ? p.Low!=null && p.High!=null && p.Low<=p.High && Text(p.Unit,16)
                : Text(p.Expected,80) && p.Low==null && p.High==null && p.Unit=="";
            if(!valid)throw new Rule("请填写数值范围及单位，或仅填写期望结论");
        }
        if(!Points.Any(p=>p.Blocking))throw new Rule("至少设置一项放行必检项目");
    }
}

public sealed record LabReading(int Point,string Value,bool Passed,string Actor,string Evidence);
public sealed record LabProgress(string Phase,LabReading[] Readings,string Reviewer,bool Disposed,string Decider="")
{
    public static LabProgress New=>new("待检",[],"",false);
    public DateTimeOffset? NextDue(LabProtocol spec,DateTimeOffset created)
    {
        if(Phase=="已拒绝" || Disposed)return null;
        return spec.Points.Select((p,i)=>Readings.Any(r=>r.Point==i+1)?(DateTimeOffset?)null:created.AddDays(p.Day)).Min();
    }

    public LabProgress Move(LabProtocol spec,string action,int point,string value,string evidence,
        string actor,bool measured,DateTimeOffset created,DateTimeOffset now,bool bound=false)
    {
        var approval=bound?"终审通过":"模拟放行";
        if(Disposed)throw new Rule("留样已处置",409);
        if(action=="处置")
        {
            if((Phase!=approval && Phase!="已拒绝") || now<created.AddDays(spec.KeepDays) || NextDue(spec,created)!=null)
                throw new Rule("须到达留样期限且完成检验、跟踪和最终判定",409);
            return this with { Disposed=true };
        }
        if(Phase=="已拒绝")throw new Rule("该样品已拒绝",409);
        if(action is "检验" or "复测")
        {
            if(actor==Reviewer || actor==Decider)throw new Rule("本次复核或终审人不得补录检验结果",403);
            if(point<1 || point>spec.Points.Length || !LabProtocol.Text(evidence,120))
                throw new Rule("请核对检验项目和原始报告编号");
            var p=spec.Points[point-1];
            if(now<created.AddDays(p.Day))throw new Rule("尚未到该考察时间点",409);
            var prior=Readings.SingleOrDefault(x=>x.Point==point);
            if((prior==null)!=(action=="检验") || prior?.Passed==true)
                throw new Rule("已通过项目不得改写，超限请走复测",409);
            if(prior?.Evidence==evidence)throw new Rule("复测需提供新的报告编号");
            var reading=new LabReading(point,value,p.Evaluate(value),actor,evidence);
            LabReading[] all=[..Readings.Where(x=>x.Point!=point),reading];
            var missing=spec.Points.Where((x,i)=>x.Blocking && !all.Any(r=>r.Point==i+1)).Any();
            var phase=all.Any(x=>!x.Passed)?"隔离":missing?"待检":
                Phase==approval?Phase:"待复核";
            return new(phase,all,phase==approval?Reviewer:"",false,phase==approval?Decider:"");
        }
        if(measured || actor==Reviewer)throw new Rule("检验、独立复核与最终判定须由不同人员完成",403);
        return action switch
        {
            "复核" when Phase=="待复核"=>this with {Phase="待终审",Reviewer=actor},
            _ when action==approval && Phase=="待终审"=>this with {Phase=approval,Decider=actor},
            "拒绝" when Phase is "隔离" or "待终审" or "待复核"=>this with {Phase="已拒绝",Decider=actor},
            _=>throw new Rule("当前检验状态不允许此操作",409)
        };
    }
}
