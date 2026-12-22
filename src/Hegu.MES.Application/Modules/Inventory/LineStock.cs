namespace Hegu.MES.Application.Modules.Inventory;

public interface ILineStock : IAllocationRepository
{
    Task<decimal> UsedAmount(string batch, string lot, string target);
    Task<bool> WasIssued(string batch, string target, string lot);
    Task<int> ReturnToWarehouse(string lot, decimal qty);
    Task<bool> IsAssignedElsewhere(string batch, string lot, string target);
    Task<int> DeductWarehouse(string lot, decimal qty);
    Task<int> Issue(string id, string batch, string lot, string target, decimal qty);
    Task<bool> ActiveGrant(string aid);
    Task<string> OpenGrant(string id, string aid, int n, string lot, string actor, string batch, string terminal);
}

internal sealed class LineStock(ILineStock stock)
{
    private static void RequireWrite(int changed)
    {
        if (changed != 1) throw new Rule("库存已变化，请核对物料批号与设备", 409);
    }

    internal async Task Issue(string id, MaterialMovement move, MaterialLot locked, bool exclusive,
        Func<decimal, Task> checkWarehouse)
    {
        var (batch, lot, target, qty) = move;
        var elsewhere = exclusive && await stock.IsAssignedElsewhere(batch, lot, target);
        await checkWarehouse(move.AfterIssue(locked, elsewhere));
        RequireWrite(await stock.DeductWarehouse(lot, qty));
        RequireWrite(await stock.Issue(id, batch, lot, target, qty));
    }

    internal async Task ReturnRemainder(MaterialMovement move)
    {
        var (batch, lot, target, qty) = move;
        move.CheckRemainder(await stock.UsedAmount(batch, lot, target), await stock.WasIssued(batch, target, lot));
        RequireWrite(await stock.ReturnToWarehouse(lot, qty));
    }

    internal async Task<string> Reserve(string id, ScanMaterial scan, string actor, string terminal)
    {
        var (batch, lot, device, units) = scan;
        var allocation = await stock.LockAllocation(batch, lot, device);
        allocation.Reserve(units, await stock.ActiveGrant(allocation.Id));
        var expires = await stock.OpenGrant(id, allocation.Id, units, lot, actor, batch, terminal);
        if (string.IsNullOrWhiteSpace(expires)) throw new Rule("预留授权未生成，请刷新重试", 409);
        await stock.Save(allocation);
        return expires;
    }

    internal async Task<decimal> Handover(string id, MaterialMovement move, string dest)
    {
        var (batch, lot, target, qty) = move;
        var allocation = await stock.LockAllocation(batch, lot, target);
        allocation.Handover(qty, target, dest, await stock.ActiveGrant(allocation.Id));
        RequireWrite(await stock.Issue(id, batch, lot, dest, qty));
        await stock.Save(allocation);
        return allocation.Quantity;
    }

    internal async Task<decimal> Withdraw(MaterialMovement move, bool returnToWarehouse)
    {
        var (batch, lot, target, qty) = move;
        var allocation = await stock.LockAllocation(batch, lot, target);
        allocation.Withdraw(qty);
        await stock.Save(allocation);
        if (returnToWarehouse) RequireWrite(await stock.ReturnToWarehouse(lot, qty));
        return allocation.Quantity;
    }
}
