namespace Hegu.MES.Domain;

public sealed class StockAllocation : AggregateRoot<string>
{
    public decimal Quantity { get; private set; }
    public decimal Reserved { get; private set; }
    public decimal Available => Quantity - Reserved;

    public StockAllocation(string id, decimal quantity, decimal reserved) : base(id)
    {
        if (reserved < 0 || reserved > quantity) throw new Rule("预留与库存不一致，请核账");
        Quantity = quantity;
        Reserved = reserved;
    }

    void Check(decimal amount)
    {
        if (amount <= 0 || amount > Available) throw new Rule("线边可用量不足，检查离线预留量");
    }

    public void Consume(int units, bool blocked)
    {
        if (units != 1) throw new Rule("扫码每次只允许一个整包装");
        if (blocked) throw new Rule("已冻结的授权需要主管核账");
        Withdraw(units);
    }

    public void Withdraw(decimal amount)
    {
        Check(amount);
        Quantity -= amount;
    }

    public void Reserve(int units, bool alreadyActive)
    {
        Check(units);
        if (alreadyActive) throw new Rule("此设备该物料已有预留，请先交账");
        Reserved += units;
    }

    public void Handover(decimal amount, string from, string to, bool active)
    {
        Check(amount);
        if (active || Reserved > 0) throw new Rule("请先处理未结预留");
        if (from == to || amount != Quantity) throw new Rule("请结清旧机预留并转移全部核实余量");
        Quantity = 0;
    }
}

public sealed record MaterialLot(string Material, bool Expired, bool Frozen, decimal OnHand)
{
    public void EnsureUsable(IEnumerable<string> recipe)
    {
        if (!recipe.Contains(Material)) throw new Rule("错料或包材不匹配，已拦截");
        if (Expired) throw new Rule("物料已过期，禁止投料或发料");
        if (Frozen) throw new Rule("批次已冻结，禁止使用");
    }

    public void EnsureIssuable(decimal amount, bool assignedElsewhere)
    {
        if (amount <= 0 || amount > OnHand) throw new Rule("仓库可用数量不足");
        if (assignedElsewhere) throw new Rule("该批物料已有指定设备");
    }
}
