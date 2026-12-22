namespace Hegu.MES.Application;

public interface IPurchasing : Modules.Purchasing.IPurchaseOrders
{
    Task Create(PurchaseOrder order, decimal? price, DateOnly due, DateOnly? needDay, decimal? openQty, string offer,string reason);
    Task Record(string operation, string code, int revision, string status, string lot);
    Task SaveVendor(VendorRequest vendor, string actor, DateOnly valid);
    Task Inquire(string code, string material, decimal qty, string zone, DateOnly due, string actor, string note);
    Task Quote(string code, string inquiry, string supplier, decimal price, DateOnly delivery, DateOnly valid, string actor, string note);
    Task Inspect(string lot, string verdict, string report, string actor, string note);
    Task<string> Disposition(string lot);
    Task<string> Match(string po, string snapshot, long previous, decimal claimed, string reference, string actor, string note);
}
