namespace Hegu.MES.Domain;

public record PurchaseOrder(string Code, string Material, string Supplier, string Zone,
    decimal Qty, decimal Received, string Status, string Requester, int Revision)
{
    public static PurchaseOrder Submit(string code, string material, string supplier, string zone,
        decimal quantity, string actor)
    {
        if (string.IsNullOrWhiteSpace(supplier) || supplier.Length > 80) throw new Rule("请核对供应商名称");
        if (quantity <= 0 || quantity > 10000000 || decimal.Round(quantity, 3) != quantity)
            throw new Rule("采购数量必须为正且最多三位小数");
        return new(code, material, supplier, zone, quantity, 0, "待审批", actor, 1);
    }

    public PurchaseOrder Apply(string command, string actor, int version, decimal amount = 0)
    {
        var status = Transition(command, actor, version, amount);
        return this with { Status = status, Received = Received + amount, Revision = checked(Revision + 1) };
    }

    public string Transition(string command, string actor, int version, decimal amount = 0)
    {
        if (version != Revision) throw new Rule("采购单已变化，请刷新核对", 409);
        if (command != "poReceive" && amount != 0 || decimal.Round(amount, 3) != amount)
            throw new Rule("请核对收货数量");
        if (command is "poApprove" or "poReject" && actor == Requester)
            throw new Rule("提单人不能审批自己的采购单", 403);
        if (command == "poCancel" && actor != Requester)
            throw new Rule("仅提单人可以撤销待审批采购单", 403);
        return (Status, command) switch
        {
            ("待审批", "poApprove") => "已批准",
            ("待审批", "poReject") => "已驳回",
            ("待审批", "poCancel") => "已撤销",
            ("已批准" or "部分到货", "poClose") => "已关闭",
            ("已批准" or "部分到货", "poReceive") when amount > 0 && amount <= Qty - Received =>
                Received + amount == Qty ? "已收齐" : "部分到货",
            ("已批准" or "部分到货", "poReceive") => throw new Rule("收货数量必须大于零且不超过待收数量"),
            _ => throw new Rule("当前采购状态不允许执行此操作", 409)
        };
    }
}

public record Incoming(string Material, DateOnly Due, decimal Qty, bool Pending);
public static class IncomingSupply
{
    // Late receipts cannot cover earlier shortages, even if a later day has surplus.
    public static decimal Cover(DateOnly today, IEnumerable<Incoming> incoming, IEnumerable<(DateOnly Day, decimal Qty)> needs)
    {
        var arrivals = new Queue<Incoming>(incoming.Where(x => !x.Pending && x.Due >= today).OrderBy(x => x.Due));
        decimal available = 0, covered = 0;
        foreach (var (day, qty) in needs.OrderBy(x => x.Day))
        {
            while (arrivals.TryPeek(out var next) && next.Due <= day) available += arrivals.Dequeue().Qty;
            var used = Math.Min(available, Math.Max(0, qty));
            available -= used; covered += used;
        }
        return covered;
    }
}
