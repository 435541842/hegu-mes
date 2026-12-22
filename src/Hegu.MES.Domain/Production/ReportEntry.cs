namespace Hegu.MES.Domain;

// Reported includes pending entries. Only confirmed entries contribute to sellable output.
public sealed record ReportEntry(string Id, string Device, int Units, bool Confirmed, int Revision)
{
    public int Confirm(int expected)
    {
        if (Confirmed || expected != Revision) throw new Rule("该笔已确认或不属于当前批次");
        return Units;
    }

    public ReportChange Correct(int expected, int units, BatchLimit limit, decimal reported,
        decimal output, decimal packed, decimal labeled)
    {
        if (expected != Revision) throw new Rule("记录不存在或状态已变化", 409);
        if (units is < 0 or > 10000000) throw new Rule("请输入有效箱数");
        var delta = units - Units;
        if (delta == 0) throw new Rule("箱数没有变化");
        if (delta > 0 && limit.MaxQuantity is decimal max && reported + delta > max)
            throw new Rule("修正后超过严格分批上限");
        if (Confirmed && output + delta < Math.Max(packed, labeled))
            throw new Rule("修正后产量不能低于已装箱或贴标量");
        return new ReportChange(this, units);
    }
}

public sealed record ReportChange(ReportEntry Original, int Units)
{
    public int Delta => Units - Original.Units;
    public int YieldDelta => Original.Confirmed ? Delta : 0;
    public bool Void => Units == 0;
    public string Describe(string reason) =>
        $"{Original.Id} · {(Original.Confirmed ? "已确认" : "待确认")} · {Original.Units} → {Units} 箱 · {reason}";
}
