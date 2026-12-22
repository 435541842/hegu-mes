namespace Hegu.MES.Domain;

using System.Text.RegularExpressions;

public record DecisionIntent(string Topic,int Days,int Line,bool Today)
{
    static string Number(Match match)
    {
        const string digits="零一二三四五六七八九";
        var value=match.Value.Replace('两','二');
        var parts=value.Split('十');
        if(parts.Length>2 || parts.Any(p=>p.Length>1))throw new Rule("请用数字标注产线与天数");
        if(parts.Length==1)return digits.IndexOf(value[0]).ToString();
        int tens=parts[0]==""?1:digits.IndexOf(parts[0][0]);
        return (10*tens+(parts[1]==""?0:digits.IndexOf(parts[1][0]))).ToString();
    }
    public static DecisionIntent Parse(string? question,int days,int line)
    {
        var q=(question??"").Trim();
        if(q.Length>120 || q.Any(char.IsControl) || days is <1 or >30 || line<0)
            throw new Rule("问题限 120 字，请选择 1 至 30 天和有效产线");
        bool Has(params string[] words)=>words.Any(q.Contains);
        if(Has("删除","修改","执行","更新","创建","下单","放行","调拨","审批","批准","写入","冻结","关闭","跨厂","集团","去年","上月","上周","本周","本月","前天","明天","季度","去年同期","小时","班次","白班","夜班","今年","上个","同比")
           || Regex.IsMatch(q,@"[;{}=]|[0-9][-/年]|[0-9]月|[a-zA-Z]"))
            throw new Rule("仅支持本厂只读分析，可问“近7天1号线产量如何”或“哪些物料可能短缺”");
        q=Regex.Replace(q,@"\s+","");
        q=Regex.Replace(q,@"[一二两三四五六七八九十]+(?=[号条]?(?:产线|线|天|周))",Number);
        q=q.Replace("近1周","近7天").Replace("过去1周","过去7天").Replace("近2周","近14天").Replace("过去2周","过去14天");
        if(Regex.IsMatch(q,@"\d周|[0-9]日|[0-9]个月") || Has("上周","下周","上个月","半个月","近一个月","上个","下个月"))
            throw new Rule("请按天数查询，例如近 7 天或近 14 天");
        var lines=Regex.Matches(q,@"(?:产线|第)?([0-9]+)[号条]?(?:产线|线)|产线([0-9]+)");
        var spans=Regex.Matches(q,@"([0-9]+)\s*天");
        if(lines.Count>1 || spans.Count>1)throw new Rule("一次请选择一条产线和一个周期");
        if(lines.Count==1){
            var m=lines[0];
            if(!int.TryParse(m.Groups[1].Success?m.Groups[1].Value:m.Groups[2].Value,out line) || line<=0)
                throw new Rule("产线编号无效");
        }
        if(Has("全厂","所有产线","各产线")){
            if(lines.Count!=0)throw new Rule("请只选择全厂或一条产线");
            line=0;
        }
        bool today=Has("今天","今日"),yesterday=Has("昨日","昨天");
        if(today && yesterday || (today || yesterday) && spans.Count!=0)throw new Rule("请只指定一个统计周期");
        if(spans.Count==1 && (!int.TryParse(spans[0].Groups[1].Value,out days) || days is <1 or >30))
            throw new Rule("可查询最近 1 至 30 个完整生产日");
        if(today || yesterday)days=1;
        var topic=q=="" || Has("报告","简报","经营","日报","周报","总体","概况")?"report":
            Has("成本","超支","降本","费用")?"cost":
            Has("物料","缺料","短缺","库存","临期","补货","备料","采购","原料")?"stock":
            Has("报修","故障","设备","检修","保养","维修")?"equipment":
            Has("质量","检验","质检","合格","不良","品控")?"quality":
            Has("报工","产量","生产","产出","异常","停机","发运","发货","出货","报废","损耗","多少箱")?"production":
            throw new Rule("未识别查询主题，请选择下方示例或输入生产、质量、物料、设备、成本问题");
        if(Has("未来","下周","预测") && (topic is not ("stock" or "equipment") || spans.Count>0 && days!=7))
            throw new Rule("仅提供未来 7 日物料耗用和设备报修估计");
        if((today || yesterday || spans.Count>0) && Has("周报"))throw new Rule("周报统计最近 7 个完整生产日，请勿重复指定时间");
        if(Has("日报"))days=1;
        if(Has("周报"))days=7;
        if(topic=="stock" && line!=0)throw new Rule("库存与物料计划为全厂共享，请选择全厂");
        return new(topic,days,line,today);
    }
}

// Rolling one-step validation on complete weekly buckets. Reserve the last week
// for an independent error and refit on all observations only after scoring.
public record WeeklyForecast(decimal? Estimate,decimal? LastError,decimal? Alpha,int Samples,string Note)
{
    public static WeeklyForecast Fit(decimal[] buckets)
    {
        var start=Array.FindIndex(buckets,x=>x!=0);
        var x=start<0?Array.Empty<decimal>():buckets[start..];
        if(x.Any(n=>n<0))return new(null,null,null,x.Length,"存在净冲减周，请核对冲销与补传");
        if(x.Length<5 || x.Count(n=>n>0)<3)return new(null,null,null,x.Length,"样本不足，至少 5 周且 3 周有记录");
        decimal Predict(decimal alpha,int length)
        {
            var level=x[0];
            for(int i=1;i<length;i++)level+=alpha*(x[i]-level);
            return level;
        }
        var best=Enumerable.Range(1,10).Select(n=>n/10m)
            .MinBy(a=>Enumerable.Range(1,x.Length-2).Sum(k=>Math.Abs(Predict(a,k)-x[k])));
        var error=Math.Abs(Predict(best,x.Length-1)-x[^1]);
        var next=Predict(best,x.Length);
        return new(decimal.Round(next,3),decimal.Round(error,3),best,x.Length,
            error>x.Average()/2?"上周误差较大，仅供复核":"本地指数平滑");
    }
}

public record OutputSignal(decimal Median,decimal Limit,bool Low)
{
    public static OutputSignal? Detect(IEnumerable<long> history,long boxes)
    {
        static decimal Median(decimal[] x){
            Array.Sort(x);
            return (x[x.Length/2]+x[(x.Length-1)/2])/2;
        }
        var active=history.Where(n=>n>0).Select(n=>(decimal)n).ToArray();
        if(active.Length<5)return null;
        var center=Median(active);
        var mad=Median(active.Select(n=>Math.Abs(n-center)).ToArray());
        var limit=Math.Max(0,center-Math.Max(3*mad,center*.2m));
        return new(center,limit,boxes>0 && boxes<limit);
    }
}
