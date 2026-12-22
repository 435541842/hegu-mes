namespace Hegu.MES.Contracts;

public sealed record PurchaseRequest(string Id, string Device, string Material, string Supplier, string Zone, decimal Qty,
    string Due, string Note, decimal? Price = null, string? NeedDay = null, decimal? OpenQty = null, string? Offer = null) : IOperationRequest;
public sealed record PurchaseDecision(string Id, string Device, string Po, int Revision, string Note) : IOperationRequest;
public sealed record PurchaseReceipt(string Id, string Device, string Po, int Revision, decimal Qty, string Made, string Note, string? Lot = null) : IOperationRequest;
