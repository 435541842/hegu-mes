namespace Hegu.MES.Application;

public record DecisionFinding(string Name,string Value,string Basis,string Suggestion,int Priority=0,
    decimal[]? Weeks=null,WeeklyForecast? Forecast=null);
public record DecisionSection(string Key,string Title,string Value,string Summary,string Source,
    DecisionFinding[] Rows,int Total,int Alerts)
{
    public static DecisionSection Create(string key,string title,string value,string summary,string source,
        IEnumerable<DecisionFinding> findings)
    {
        var rows=findings.OrderByDescending(r=>r.Priority).ToArray();
        return new(key,title,value,summary,source,rows.Take(30).ToArray(),rows.Length,rows.Count(r=>r.Priority==2));
    }
}

public static class DecisionReport
{
    public static decimal? FailureRate(long failures,long checks)=>checks==0?null:decimal.Round(failures*100m/checks,2);
    public static string Rate(decimal? value)=>value is null?"无检验记录":$"{value:0.##}%";
    public static DecisionSection Production(LineDay[] rows,Dictionary<int,string> names,DateOnly lo,DateOnly hi,bool partial)
    {
        var now=rows.Where(x=>x.Day>=lo).ToArray();
        var before=rows.Where(x=>x.Day<lo).ToArray();
        var previous=before.Sum(x=>x.Boxes);
        var total=now.Sum(x=>x.Boxes);
        var trend=partial?"今日尚未结束，不作整日比较":previous==0?"上期无确认产量":$"较上期 {(total-previous)*100m/previous:+0.##;-0.##;0}%";
        var findings=now.GroupBy(r=>r.Line).Select(g=>{
            var history=before.Where(r=>r.Line==g.Key).Select(r=>r.Boxes);
            var low=g.Where(r=>!partial && OutputSignal.Detect(history,r.Boxes)?.Low==true).ToArray();
            var pending=g.Sum(r=>r.Pending);
            var stops=g.Sum(r=>r.Downtime);
            var signal=OutputSignal.Detect(history,0);
            var evidence=signal==null?"上期生产样本不足":$"上期中位 {signal.Median:0.##} 箱，低产阈值 {signal.Limit:0.##} 箱";
            if(low.Length>0)evidence+="，低产日 "+string.Join("、",low.Select(r=>r.Day.ToString("MM-dd")));
            var scrap=g.Any(x=>x.Missing>0)?"报废记录未齐":$"报废 {g.Sum(x=>x.Scrap):0.###} kg";
            return new DecisionFinding(names[g.Key],$"{g.Sum(r=>r.Boxes)} 箱",
                $"待核 {pending} 箱 · 停机 {stops} 分钟 · {scrap} · {evidence}",
                pending>0?"先核对未确认报工，再复核排产与停机记录。":low.Length>0?"核对低产日的计划、停机和换线记录，不能据此认定原因。":
                stops>0?"核对停机起止时间与维修单。":"对照排产核实无报工日期。",
                pending>0 || low.Length>0?2:stops>0?1:0);
        });
        return DecisionSection.Create("production","生产与异常",$"{total} 箱",
            $"{trend} · 待核 {now.Sum(x=>x.Pending)} 箱 · 发运 {now.Sum(x=>x.Shipped)} 箱 · 停机 {now.Sum(x=>x.Downtime)} 分钟",
            "运营中心 · 成品确认报工、发运和设备停机。以相邻等长上期非零产量为基线，至少 5 个生产日。",findings);
    }

    public static DecisionSection Quality(LineDay[] rows,Dictionary<int,string> names,DateOnly lo,bool partial)
    {
        var current=rows.Where(r=>r.Day>=lo).ToArray();
        var prior=rows.Where(r=>r.Day<lo);
        decimal? Ratio(IEnumerable<LineDay> days)=>FailureRate(days.Sum(r=>r.Failures),days.Sum(r=>r.Checks));
        var checks=current.Sum(r=>r.Checks);
        var failures=current.Sum(r=>r.Failures);
        var findings=current.GroupBy(r=>r.Line).Select(g=>{
            var previous=prior.Where(r=>r.Line==g.Key);
            var rate=Ratio(g);
            var failed=g.Sum(r=>r.Failures);
            var comparable=!partial && g.Sum(r=>r.Checks)>=20 && previous.Sum(r=>r.Checks)>=20;
            var change=comparable?$"变化 {rate-Ratio(previous):+0.##;-0.##;0} 个百分点":"样本不足或生产日未结束，不判趋势";
            return new DecisionFinding(names[g.Key],Rate(rate),$"未通过 {failed} / {g.Sum(r=>r.Checks)} 次 · 上期 {Rate(Ratio(previous))} · {change}",
                failed>0?"复核未通过的检验与对应批次，按原质检流程处置。":rate==null?"检查抽检覆盖和录入完整性。":"继续按检验计划抽检。",failed>0?2:rate==null?1:0);
        });
        return DecisionSection.Create("quality","检验未通过率",Rate(Ratio(current)),$"未通过 {failures} / {checks} 次 · 上期 {Rate(Ratio(prior))}",
            "成品检验记录 · 按次数加权，含复检。两期各至少 20 次才比较趋势。",findings);
    }
}

