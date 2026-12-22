namespace Hegu.MES.Domain;

public record LineDay(DateOnly Day,int Line,long Boxes,long Pending,decimal Scrap,long Missing,
    long Checks,long Failures,long Shipped,long Downtime)
{
    public decimal? Loss=>Missing==0 && Boxes>0 ? decimal.Round(Scrap*1000m/Boxes,2,MidpointRounding.AwayFromZero) : null;
    public decimal? Value(string metric)=>metric switch
    {
        "boxes"=>Boxes,"pending"=>Pending,"shipped"=>Shipped,"failures"=>Failures,
        "loss"=>Loss,"downtime"=>Downtime,_=>throw new Rule("未知运营指标")
    };
}
public record OverviewLimit(int Line,string Metric,int Revision,bool Enabled,decimal Threshold)
{
    public static void Validate(string metric,decimal? threshold)
    {
        if(metric is not ("boxes" or "pending" or "shipped" or "failures" or "loss" or "downtime") ||
           threshold is null or <=0 or >1000000000 || decimal.Round(threshold.Value,metric=="loss"?2:0)!=threshold)
            throw new Rule("请核对预警指标和正数阈值，仅每箱报废允许两位小数");
    }
    public bool Triggered(LineDay row, DateOnly today)
    {
        if(!Enabled || row.Line!=Line || row.Day>today || row.Value(Metric) is not decimal value)return false;
        return Metric is "boxes" or "shipped" ? row.Day<today && value<Threshold : value>=Threshold;
    }
}
public record AlertStep(DateOnly Day,int Line,string Metric,int Revision,int RuleVersion,decimal Observed,
    string State,string Actor,string Note,DateTimeOffset At)
{
    public static string Status(AlertStep? last,int version,decimal observed)
    {
        if(last==null || last.RuleVersion!=version || last.State=="已退回")return "待认领";
        if(last.State=="已处理" && last.Observed!=observed)return "待认领";
        return last.State;
    }
    public static string Next(string state,string decision,bool owner)
    {
        if(state=="待认领" && decision=="认领")return "处理中";
        if(state=="处理中" && decision is "处理" or "退回")
        {
            if(!owner)throw new Rule("仅认领人或管理员可操作",403);
            return decision=="处理"?"已处理":"已退回";
        }
        throw new Rule("预警状态已变化，请刷新后重试",409);
    }
}
