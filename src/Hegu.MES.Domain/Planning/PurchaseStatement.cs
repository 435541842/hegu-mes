namespace Hegu.MES.Domain;

public sealed record PurchaseStatement(string Snapshot, long Previous, bool Ready, decimal Accepted, decimal Price)
{
    public decimal Payable => decimal.Round(Accepted * Price, 2, MidpointRounding.AwayFromZero);

    public string Compare(string snapshot, long previous, decimal claimed)
    {
        if (!Ready || Snapshot != snapshot || Previous != previous)
            throw new Rule("请核对单价、收货、质检、退换货及最新对账记录后刷新", 409);
        if (claimed is < 0 or > 100000000000000m || decimal.Round(claimed, 2) != claimed)
            throw new Rule("对账金额应为非负数，最多两位小数");
        return claimed == Payable ? "已核对" : "有差异";
    }
}
