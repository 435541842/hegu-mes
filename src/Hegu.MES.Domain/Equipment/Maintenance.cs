namespace Hegu.MES.Domain;

public static class Maintenance
{
    public static void CheckMoney(decimal? value)
    {
        if(value is <0 or >10000000 || value.HasValue && decimal.Round(value.Value,2)!=value)
            throw new Rule("费用或费率须在 0 至 1000 万之间，最多两位小数");
    }

    public static string[] Tasks(string? value)
    {
        if(string.IsNullOrEmpty(value))return [];
        var items=value.Split('|');
        if(items.Length>12 || items.Distinct().Count()!=items.Length ||
           items.Any(x=>x.Trim()!=x || x.Length is <1 or >40 || x.Any(char.IsControl)))
            throw new Rule("请用 | 分隔最多 12 个不同检查项，每项 1 至 40 字，去掉首尾空格");
        return items;
    }

    public static void Verify(string? checklist,string[]? findings,string result)
    {
        var tasks=Tasks(checklist);
        if(tasks.Length==0 && (findings==null || findings.Length==0))return;
        if(findings==null || findings.Length!=tasks.Length || findings.Any(x=>x is not ("正常" or "异常")) ||
            (result=="异常")!=findings.Contains("异常"))throw new Rule("请逐项完成检查，任一异常须报修");
    }

    public static void Job(string action,long? andon,int? revision,string? priority,int? minutes,decimal? hourly,decimal? external)
    {
        if((andon!=null || revision!=null) && (action!="repairOpen" || andon is not >0 || revision is not >0))
            throw new Rule("请从设备安灯详情选择有效呼叫和版本");
        if(priority!=null && (action!="repairOpen" || priority is not ("普通" or "紧急")))
            throw new Rule("请核对报修优先级");
        if(minutes==null && hourly==null && external==null)return;
        if(action!="repairFinish" || minutes is null or <0 or >60000 || hourly==null || external==null)
            throw new Rule("完工时请一并录入本次工时分钟、小时费率及外协费用，无费用填零");
        CheckMoney(hourly);
        CheckMoney(external);
    }
}
