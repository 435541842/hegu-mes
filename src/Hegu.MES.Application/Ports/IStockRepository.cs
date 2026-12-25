namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
public interface IAllocationRepository
{
    Task<StockAllocation> LockAllocation(string batch, string lot, string target);
    Task<bool> Blocked(string aid);
    Task Save(StockAllocation allocation);
}
public interface IStockRepository : IWeighingRepository, Modules.Inventory.ILineStock, Modules.Purchasing.IReceiptStock
{
    Task<MaterialLot> LockLot(string lot, bool shared);
    Task<int> SetFrozen(string lot, bool value);
    Task<long?> Stop(string lot, string actor, string note, string operation, bool emergency, int minutes);
    Task ReviewStop(string lot, string actor, string note, string operation, long ticket, int revision);

    Task<JsonObject> LockGrant(string grant, string batch, string device, bool supervisor);
    Task<int> Reconcile(string aid, decimal qty, decimal balance);
    Task<int> CloseGrant(string grant);
    Task<int> Hold(string grant);
    Task<int> UseGrant(string grant);
    Task<int> ConsumeReserved(string aid);
    Task<int> ReturnReserved(string aid, decimal qty);
    Task<JsonObject> LockReportGrant(string grant, string batch, string device, string actor, string terminal);
    Task<bool> OutstandingGrant(string batch);
    Task<bool> RemainingStock(string batch);
}
