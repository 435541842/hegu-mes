namespace Hegu.MES.Domain;

public static class AnalyticsPolicy
{
    static readonly string[] Dimensions = ["place","status","name","day","month","unit"];
    public static void Validate(string name,string rows,string columns,string metric,string chart,string frequency,int hour)
    {
        if(string.IsNullOrWhiteSpace(name) || name.Length>48 || name.Trim()!=name || name.Any(char.IsControl))
            throw new Rule("报表名称须为 1 至 48 个可见字符");
        if(!Dimensions.Contains(rows) || columns!="" && !Dimensions.Contains(columns) || rows==columns)
            throw new Rule("请选择不同的行列维度");
        if(metric is not ("count" or "sum" or "avg" or "max" or "min") || chart is not ("bar" or "line" or "table"))
            throw new Rule("请选择支持的指标和图形");
        if(frequency is not ("" or "day" or "week" or "month") || hour is <0 or >23)
            throw new Rule("请检查订阅周期和发送时间");
    }

    // Calendar boundaries in China Standard Time. Each run covers the preceding closed period.
    public static DateTimeOffset? Next(string frequency,int hour,DateTimeOffset now)
    {
        if(frequency=="")return null;
        var local=now.ToOffset(TimeSpan.FromHours(8));
        var date=DateOnly.FromDateTime(local.Date);
        var start=frequency switch {
            "week"=>date.AddDays(-(((int)date.DayOfWeek+6)%7)),
            "month"=>date.AddDays(1-date.Day),
            "day"=>date,
            _=>throw new Rule("未知周期")
        };
        var candidate=new DateTimeOffset(start.ToDateTime(new TimeOnly(hour,0)),local.Offset);
        if(candidate<=local)candidate=frequency=="month"?candidate.AddMonths(1):candidate.AddDays(frequency=="week"?7:1);
        return candidate.ToUniversalTime();
    }

    public static (DateOnly From,DateOnly To) Period(string frequency,DateTimeOffset due)
    {
        var end=DateOnly.FromDateTime(due.ToOffset(TimeSpan.FromHours(8)).Date);
        return (frequency switch {
            "day"=>end.AddDays(-1),"week"=>end.AddDays(-7),"month"=>end.AddMonths(-1),
            _=>throw new Rule("未知周期")
        },end.AddDays(-1));
    }
}
