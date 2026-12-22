namespace Hegu.MES.Application.Modules.Purchasing;

public interface IPurchaseOrders
{
    Task<PurchaseOrder> Lock(string code);
    Task Change(PurchaseOrder order, PurchaseOrder next, string actor, string operation, string reason);
    Task Queue(string po, string lot);
    Task CheckSupplier(string supplier);
    Task CheckDate(string material, DateOnly made);
}

public interface IReceiptStock
{
    Task<int> Receive(string lot, string mat, string supplier, DateOnly made, decimal qty, string zone);
}

public interface IPartnerDirectory
{
    Task Partner(string kind, string name);
}

public sealed class PurchaseProcessing(IPurchaseOrders orders)
{
    // Both the single-step command and the last workflow vote use this path.
    public async Task<PurchaseOrder> Decide(string code, string command, string actor, int? revision,
        string operation, string reason)
    {
        var order = await orders.Lock(code);
        var next = order.Apply(command, actor, revision ?? order.Revision);
        if (command == "poApprove") await orders.CheckSupplier(order.Supplier);
        await orders.Change(order, next, actor, operation, reason);
        return next;
    }

    internal async Task<PurchaseOrder> Receive(string code, string actor, int revision, string operation,
        string reason, string lot, DateOnly made, decimal quantity, IReceiptStock stock, IPartnerDirectory partners)
    {
        var order = await orders.Lock(code);
        var next = order.Apply("poReceive", actor, revision, quantity);
        if (string.IsNullOrWhiteSpace(lot) || lot.Length > 80 || lot.Any(char.IsControl) || lot.Contains('/') || lot.Contains('\\'))
            throw new Rule("请检查批号，最多 80 字且不能包含斜杠");
        await orders.CheckSupplier(order.Supplier);
        await orders.CheckDate(order.Material, made);
        await partners.Partner("供应商", order.Supplier);
        if (await stock.Receive(lot, order.Material, order.Supplier, made, quantity, order.Zone) != 1)
            throw new Rule("收货失败，请核对物料与日期");
        await orders.Queue(code, lot);
        await orders.Change(order, next, actor, operation, reason);
        return next;
    }
}
