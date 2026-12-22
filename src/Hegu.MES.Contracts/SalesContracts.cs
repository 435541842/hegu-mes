namespace Hegu.MES.Contracts;

public sealed record CustomerRequest(string Id,string Device,string Customer,string Contact,string Phone,string Address,
    decimal Credit,int Days,bool? Enabled,int Revision,string Note):IOperationRequest;
public sealed record SellingPriceRequest(string Id,string Device,string Customer,string Product,decimal Price,
    int Version,string Valid,string Note):IOperationRequest;
public sealed record SellRequest(string Id,string Device,string Customer,string Product,int Qty,string Due,
    int Version,string Note,string? Sale=null):IOperationRequest;
public sealed record CustomerReturnRequest(string Id,string Device,string Batch,string Slip,string Kind,
    int Qty,string Reference,string Note):IOperationRequest;
public sealed record CollectionRequest(string Id,string Device,string Sale,long Revision,string Kind,
    decimal Amount,string Reference,string Booked,string Note):IOperationRequest;
