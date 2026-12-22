namespace Hegu.MES.Domain;

using System.Globalization;
public sealed record CostLine(string Account,decimal Debit,decimal Credit);

public static class CostPeriod
{
    public static DateOnly Month(string? input, DateOnly today, bool completed)
    {
        if(!DateOnly.TryParseExact(input+"-01","yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var month)
            || month.Year<2000 || month>today || completed && month.AddMonths(1)>today)
            throw new Rule(completed?"只能结转已结束的自然月":"请选择不晚于本月的核算月份");
        return month;
    }

    public static void Pool(string? basis,params decimal?[] fees)
    {
        if(basis is not ("产量" or "生产时长") ||
            fees.Any(x=>x is not decimal value || value<0 || value>100000000 || decimal.Round(value,2)!=value))
            throw new Rule("请选择分摊依据并填写四项费用，每项 0 至 1 亿元，最多两位小数");
    }

    public static CostLine[] Transfer(decimal finished,decimal intermediate,decimal materials,
        decimal labor,decimal overhead,decimal depreciation,decimal water,decimal power,decimal gas=0,decimal steam=0)
    {
        CostLine[] lines=[
            new("库存商品",finished,0),new("自制半成品",intermediate,0),
            new("生产成本-材料",0,materials),new("生产成本-人工",0,labor),
            new("生产成本-其他制造费用",0,overhead),new("生产成本-折旧",0,depreciation),
            new("生产成本-水费",0,water),new("生产成本-电费",0,power),
            new("生产成本-燃气",0,gas),new("生产成本-蒸汽",0,steam)
        ];
        if(finished+intermediate<=0 || lines.Any(x=>x.Debit<0 || x.Credit<0 || decimal.Round(x.Debit+x.Credit,2)!=x.Debit+x.Credit)
            || lines.Sum(x=>x.Debit)!=lines.Sum(x=>x.Credit))
            throw new Rule("结转金额须大于零且借贷平衡，请复核费用明细");
        return lines.Where(x=>x.Debit+x.Credit>0).ToArray();
    }

    public static CostLine[] Reverse(IEnumerable<CostLine> lines)=>
        lines.Select(l=>new CostLine(l.Account,l.Credit,l.Debit)).ToArray();
}
