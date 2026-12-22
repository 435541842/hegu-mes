namespace Hegu.MES.Application;

public interface IInventory : Modules.Purchasing.IPartnerDirectory
{
    Task<WarehouseLot> Lock(string lot);
    Task<(LotBalance Balance, bool Expired)> ReadBalance(string lot);
    Task SaveReturn(string id, WarehouseLot item, string mode, string slip);
    Task<SupplierReturn> LockReturn(string id);
    Task ReceiveReplacement(SupplierReturn order, string lot, DateOnly made, decimal qty);
    Task SaveReplacement(string id, string returnId, string lot, string slip);
    Task<bool> HasPending(string lot);
    Task<StockCount> LockPending(string lot, string count);
    Task ChangeZone(WarehouseLot lot);
    Task SaveCount(StockCount count);
    Task Resolve(StockCount count, string decision, string operation);
}
