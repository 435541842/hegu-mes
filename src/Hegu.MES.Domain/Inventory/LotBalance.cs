namespace Hegu.MES.Domain;

// All quantities are in the lot's own unit. Reserved stock is already part of Line.
public sealed record LotBalance(string Lot, decimal Received, decimal Recorded, decimal Adjusted, decimal Issued,
    decimal Returned, decimal Remainder, decimal Consumed, decimal Warehouse, decimal Expected, decimal Line,
    decimal Reserved, decimal Granted, decimal LineGap, decimal GrantGap, string? Pending, bool Frozen, decimal SupplierReturned = 0)
{
    public decimal WarehouseGap => Warehouse - Expected;
    public decimal Difference => Received + Adjusted - SupplierReturned - Warehouse - Line - Consumed;
    public decimal Available => Line - Reserved;
    public string[] Issues
    {
        get
        {
            var issues = new List<string>();
            if (Pending != null) issues.Add("盘点差异待复核");
            if (Received != Recorded) issues.Add("收货记录与原始数量不符");
            if (WarehouseGap != 0) issues.Add("仓内余额与流水不符");
            if (LineGap != 0) issues.Add("线边余额与批次流水不符");
            if (GrantGap != 0) issues.Add("设备预留与未结授权不符");
            if (Consumed < 0 || Difference != 0) issues.Add("物料收支不平");
            return issues.ToArray();
        }
    }

    public void EnsureCleared()
    {
        if (Frozen) throw new Rule("涉及冻结物料，需质检复核");
        if (Issues.FirstOrDefault() is string issue) throw new Rule($"物料 {Lot} · {issue}，请先核对库存");
    }
}
