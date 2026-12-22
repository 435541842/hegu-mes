namespace Hegu.MES.Contracts;

public sealed record GroupNodeRequest(string Id,string Device,string Code,string Name,string Parent,bool? Factory,string Note):IOperationRequest;
public sealed record FactoryGrantRequest(string Id,string Device,string Login,string Destination,bool? Enabled,int Revision,string Note):IOperationRequest;
public sealed record GroupCatalogRequest(string Id,string Device,string Destination,string Code,bool? Recipe,string Note):IOperationRequest;
public sealed record GroupPlanRequest(string Id,string Device,string Destination,string Product,int Line,string Day,int Boxes,string Note):IOperationRequest;
public sealed record GroupRouteRequest(string Id,string Device,string Origin,string Destination,string Material,decimal Amount,string Note):IOperationRequest;
public sealed record GroupShipRequest(string Id,string Device,string Ticket,int Revision,string? SourceLot,bool? Reject,string Note):IOperationRequest;
public sealed record GroupDecisionRequest(string Id,string Device,string Ticket,int Revision,bool? Reject,string Note):IOperationRequest;
