namespace Hegu.MES.Contracts;

public sealed record SaleRequest(string Id,string Device,string Customer,string Product,int Qty,string Due) : IOperationRequest;
public sealed record CancelSaleRequest(string Id,string Device,string Sale,string Note) : IOperationRequest;
public sealed record PlanOrderRequest(string Id,string Device,string Product,int Line,string Day,int Qty,string? Sale=null) : IOperationRequest;
public sealed record MovePlanRequest(string Id,string Device,string Wo,int Line,string Day,int PreviousLine,string PreviousDay) : IOperationRequest;
public sealed record CapacityRequest(string Id,string Device,int Line,string Day,int Boxes) : IOperationRequest;
public sealed record StandardsRequest(string Id,string Device,string Product,string Rates,bool Preferred=false) : IOperationRequest;
