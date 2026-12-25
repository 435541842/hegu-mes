namespace Hegu.MES.Domain;

using System.Globalization;

public sealed record ProcessLimit(string Name,string Unit,decimal Min,decimal Target,decimal Max);
public sealed record ProcessStep(string Name,string Device,string Mode,int MinimumSeconds,ProcessLimit[] Limits)
{
    public bool Feed => Mode is "投料" or "投料与报工";
    public bool Report => Mode is "报工" or "投料与报工";
}
public sealed record ProcessReading(string Name,string Unit,decimal Value,decimal Min,decimal Target,decimal Max)
{
    public bool Passed=>Value>=Min && Value<=Max;
}

public sealed record ProcessRoute(string Name,ProcessStep[] Steps)
{
    public static bool Text(string? value,int max) => !string.IsNullOrWhiteSpace(value) && value.Length<=max &&
        value==value.Trim() && !value.Any(char.IsControl);

    public void Validate(IEnumerable<string> devices)
    {
        if(!Text(Name,64) || Steps is not { Length: >=1 and <=32 })throw new Rule("请填写路线名称和 1 至 32 道工序");
        var names=new HashSet<string>();
        foreach(var s in Steps)
        {
            if(s==null || !Text(s.Name,40) || !names.Add(s.Name))throw new Rule("工序名为空、过长或重复");
            if(s.Device!="" && !devices.Contains(s.Device))throw new Rule("工序设备未配置到该产线",409);
            if(s.Mode is not ("加工" or "投料" or "报工" or "投料与报工") || s.MinimumSeconds is <0 or >604800)
                throw new Rule("请检查工序类型及最短时长（0 至 604800 秒）");
            if(s.Limits is not { Length: >=1 and <=12 })throw new Rule("每道工序需设置 1 至 12 个参数");
            var parameters=new HashSet<string>();
            foreach(var p in s.Limits)
            {
                if(p==null || !Text(p.Name,40) || !parameters.Add(p.Name) || !Text(p.Unit,12))
                    throw new Rule("请检查参数名、重复项和单位");
                if(p.Min>p.Target || p.Target>p.Max || !Valid(p.Min) || !Valid(p.Max) || !Valid(p.Target))
                    throw new Rule("下限 ≤ 目标 ≤ 上限，绝对值不超过十亿，最多六位小数");
            }
        }
        var first=Array.FindIndex(Steps,s=>s.Feed);
        if(first<0 || Array.FindLastIndex(Steps,s=>s.Report)<first)throw new Rule("请设置投料工序和同一或后续的报工工序");
    }

    static bool Valid(decimal v)=>v is >=-1000000000 and <=1000000000 && decimal.Round(v,6)==v;

    public static ProcessReading[] Evaluate(ProcessStep step,string[]? values)
    {
        if(values==null || values.Length!=step.Limits.Length)throw new Rule("请按工序顺序完整录入参数");
        return step.Limits.Select((p,k)=>{
            var s=values[k];
            if(!Text(s,18) || s.StartsWith('.') || s.EndsWith('.') ||
               !decimal.TryParse(s,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var v) || !Valid(v))
                throw new Rule($"请核对{p.Name}，使用最多六位小数的十进制数");
            return new ProcessReading(p.Name,p.Unit,v,p.Min,p.Target,p.Max);
        }).ToArray();
    }
}

public sealed record ProcessProgress(int Position,string State)
{
    public bool Qualified=>State is "合格" or "已复核";
    public bool Blocked=>State is "超限" or "待复核";

    public ProcessProgress Next(string action,bool passed,bool independent,bool outstanding,bool elapsed,int total)
    {
        if(State=="已完成")throw new Rule("本批路线已完成",409);
        if(action=="开始" && State=="待开始")return new(Position,"执行中");
        if(action=="记录" && State is "执行中" or "合格" or "超限" or "待复核" or "已复核")
            return new(Position,!passed?"超限":Blocked?"待复核":"合格");
        if(action is "复核" or "退回" && State=="待复核")
        {
            if(!independent)throw new Rule("超限与复测记录人不得复核本次异常",403);
            return new(Position,action=="复核"?"已复核":"超限");
        }
        if(action=="完成" && Qualified)
        {
            if(outstanding)throw new Rule("存在未结离线授权，请先补传并完成核账",409);
            if(!elapsed)throw new Rule("尚未达到工序最短时长",409);
            return Position==total?new(Position,"已完成"):new(Position+1,"待开始");
        }
        throw new Rule("当前工序状态不允许此操作，请核对测量及复核记录",409);
    }

    public void Guard(string action,string mode,bool replay)
    {
        // A previously authorised offline movement remains accountable even after an excursion.
        if(replay && action=="report")return;
        if(action is "close" or "split" or "pack" or "label" or "release" or "stageWip" or "releaseWip" or "ship")
        {
            if(State!="已完成")throw new Rule("请先完成本批全部工艺工序",409);
            return;
        }
        if(action is not ("feed" or "reserve" or "report" or "confirm" or "correct"))return;
        if(Blocked)throw new Rule("工艺参数异常，请复测合格并完成独立复核",409);
        if(action=="confirm" && State=="已完成")return;
        var feed=mode is "投料" or "投料与报工";
        var report=mode is "报工" or "投料与报工";
        if(State is "待开始" or "已完成" || action switch {
            "feed" or "correct"=>!feed,
            "reserve"=>!feed || !report || !Qualified,
            _=>!report || !Qualified
        })throw new Rule("当前工序未开放该操作，请核对工艺路线、参数和工序进度",409);
    }
}
