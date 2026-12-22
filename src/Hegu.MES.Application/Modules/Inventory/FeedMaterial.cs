namespace Hegu.MES.Application;

public sealed class FeedMaterial(IAllocationRepository stock)
{
    // Caller already owns the batch and lot locks, including quality and recipe checks.
    internal async Task<AllocationReceipt> Execute(ScanMaterial scan)
    {
        var allocation = await stock.LockAllocation(scan.Batch, scan.Lot, scan.Device);
        allocation.Consume(scan.Units, await stock.Blocked(allocation.Id));
        await stock.Save(allocation);
        return new AllocationReceipt(allocation.Quantity);
    }
}
