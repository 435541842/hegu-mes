namespace Hegu.MES.Domain;

public sealed record StockCount(string Id, string Lot, string Zone, long Revision, decimal Book, decimal Counted)
{
    public decimal Difference => Counted - Book;
    public string Status => Difference == 0 ? "相符" : "待确认";
}

public sealed class WarehouseLot(string code, string kind, string zone, long revision, decimal onHand) : AggregateRoot<string>(code)
{
    public long Revision => revision;
    public string Zone { get; private set; } = zone;
    public decimal OnHand { get; private set; } = onHand;

    void CheckRevision(long expected)
    {
        if (revision != expected) throw new Rule("库存状态已变化，请刷新后再操作", 409);
    }

    public void ReturnToSupplier(long expected, decimal quantity, LotBalance balance, bool expired, bool rejectedIncoming = false)
    {
        CheckRevision(expected);
        if (balance.Lot != Id || balance.Warehouse != OnHand) throw new Rule("库存核对失败", 409);
        (rejectedIncoming ? balance with { Frozen = false } : balance).EnsureCleared();
        if (expired) throw new Rule("过期物料禁止直接退货出库，请隔离并联系质检");
        if (quantity <= 0 || quantity > OnHand || quantity != decimal.Round(quantity, 3))
            throw new Rule("退货数量须大于零且不能超过仓内余额，最多三位小数");
        OnHand -= quantity;
    }

    public void Move(long expected, string destination)
    {
        CheckRevision(expected);
        var target = WarehousePolicy.Zone(destination, kind);
        if (target == Zone || OnHand <= 0) throw new Rule("请选择不同的目标仓区并确认有在库数量");
        Zone = target;
    }

    public StockCount Count(string operation, long expected, decimal actual, string reason, bool pending)
    {
        CheckRevision(expected);
        if (pending) throw new Rule("该批已有待确认的盘点，请先处理", 409);
        if (actual < 0 || actual > 10000000 || actual != decimal.Round(actual, 3)) throw new Rule("实盘数量无效");
        if (OnHand != actual && string.IsNullOrWhiteSpace(reason)) throw new Rule("请填写盘点差异原因");
        return new StockCount(operation, Id, Zone, revision, OnHand, actual);
    }

    public decimal Review(StockCount pending, string decision)
    {
        if (pending.Lot != Id || pending.Difference == 0) throw new Rule("盘点记录与批号或状态不符", 409);
        if (decision == "驳回") return 0;
        if (decision != "通过") throw new Rule("请选择审核意见");
        if (pending.Revision != revision || pending.Book != OnHand || pending.Zone != Zone)
            throw new Rule("盘点后库存已变化，请驳回并重新盘点", 409);
        OnHand = pending.Counted;
        return pending.Difference;
    }
}
