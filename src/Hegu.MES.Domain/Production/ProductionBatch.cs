namespace Hegu.MES.Domain;

public readonly record struct BatchLimit(DateTimeOffset? Deadline, decimal? MaxQuantity)
{
    public void CheckTime(DateTimeOffset time)
    {
        if (Deadline.HasValue && time >= Deadline) throw new Rule("已到严格分批时间，请结批");
    }
    public void CanFeed(decimal completed)
    {
        if (MaxQuantity.HasValue && completed >= MaxQuantity) throw new Rule("本批已满，请分批");
    }
    public bool Report(string mode, string role, decimal total)
    {
        if (mode == "线长统一" && role is not ("leader" or "admin" or "operator")) throw new Rule("仅限线长");
        if (MaxQuantity.HasValue && total > MaxQuantity) throw new Rule("超过本批上限，请核对外箱并换批");
        return mode != "线长确认";
    }
}

public sealed record BatchReleased(string AggregateId, decimal Quantity, int Sample) : IDomainEvent;
public sealed record BatchShipped(string AggregateId, string Slip, int Quantity) : IDomainEvent;

public sealed class ProductionBatch(string code, string state, decimal output, decimal packed,
    decimal labeled, decimal shipped) : AggregateRoot<string>(code)
{
    public string State { get; private set; } = state;
    public decimal Shipped { get; private set; } = shipped;
    public decimal Packed { get; private set; } = packed;
    public decimal Labeled { get; private set; } = labeled;

    public void EnsureRunning()
    {
        if (State != "生产中") throw new Rule("批次未开工或已结束");
    }
    public void Close(bool pending, bool outstanding, bool stock, bool missing)
    {
        EnsureRunning();
        if (output <= 0) throw new Rule("尚无已确认的报工数量");
        if (pending) throw new Rule("仍有报工待确认");
        if (outstanding) throw new Rule("存在未交账设备");
        if (stock) throw new Rule("请先办理线边退料");
        if (missing) throw new Rule("配方或上游半成品存在必需物料净耗不足，请核查投料、退料与撤销记录");
        State = "已结批";
    }
    public void Store()
    {
        if (State != "已结批") throw new Rule("请先结批");
        State = "待放行";
    }
    public void Pack(int units, int? printed)
    {
        if (State is not ("生产中" or "已结批" or "待放行")) throw new Rule("批次不可装箱");
        if (units <= 0 || Packed + units > output) throw new Rule("不能超过已确认的产量");
        if (printed.HasValue && Packed + units > printed) throw new Rule("标签不足，暂停装箱");
        Packed += units;
    }
    public void Label(int units, int printed)
    {
        if (units <= 0 || Labeled + units > Math.Min(printed, output)) throw new Rule("贴标数超过已确认产量或可用标签数");
        Labeled += units;
        Packed = Math.Max(Packed, Labeled);
    }
    public void Release(int sample, int checks) => ReleaseChecked(sample,checks,null);
    public void ReleaseIndustry(int sample, IndustryProgress evidence) => ReleaseChecked(sample,0,evidence);
    private void ReleaseChecked(int sample,int checks,IndustryProgress? evidence)
    {
        if (State != "待放行") throw new Rule("只有已入库且待放行的批次可以放行");
        if (Labeled != output) throw new Rule("尚有外箱未核实贴标");
        if(evidence!=null)evidence.Guard("release",false);
        else if (checks != IndustryCatalog.Production.Checks.Length) throw new Rule("清场、首袋喷码、巡检或终检缺项");
        if (sample <= 0) throw new Rule("请输入有效正整数 qty");
        State = "已放行";
        Raise(new BatchReleased(Id, output, sample));
    }
    public void Ship(string slip, int units)
    {
        if (State != "已放行") throw new Rule("该批次尚未放行");
        if (units <= 0 || units > output - Shipped) throw new Rule("可发数量不足");
        Shipped += units;
        Raise(new BatchShipped(Id, slip, units));
    }
}
