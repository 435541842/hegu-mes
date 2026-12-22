namespace Hegu.MES.Contracts;

public sealed record PayableRequest(string Id,string Device,string Po,long Statement,long Revision,string Due,string Note) : IOperationRequest;
public sealed record VoucherRequest(string Id,string Device,string Po,long Statement,long Revision,string Kind,
    string Reference,decimal Amount,string Booked,string Note) : IOperationRequest;
public sealed record CostInputRequest(string Id,string Device,string Kind,string Target,int Revision,decimal? Price,
    string Note,decimal? Labor=null,decimal? Overhead=null) : IOperationRequest;
public sealed record CostPoolRequest(string Id,string Device,string Month,int Revision,string Basis,
    decimal? Labor,decimal? Depreciation,decimal? Water,decimal? Power,string Note):IOperationRequest;
public sealed record CostPeriodRequest(string Id,string Device,string Month,int Revision,string Run,string Note):IOperationRequest;
public sealed record CostRunRequest(string Id,string Device,string Note) : IOperationRequest;
