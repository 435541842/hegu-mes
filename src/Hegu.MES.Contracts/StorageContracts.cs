namespace Hegu.MES.Contracts;

public sealed record BinRequest(string Id,string Device,string Bin,string Warehouse,string Zone,string Area,string Rack,
    int Slots,int Route,int Cycle,bool? Enabled,int Revision,string Note):IOperationRequest;
public sealed record PalletRequest(string Id,string Device,string Pallet,decimal? Qty,string Note,
    string? Lot=null,string? Batch=null,string? Origin=null,string? Destination=null,int Revision=0,
    string? Channel=null,string? Task=null):IOperationRequest;
public sealed record ReplenishRequest(string Id,string Device,string Bin,string Material,decimal? Minimum,decimal? Target,
    bool? Enabled,int Revision,string Note):IOperationRequest;
public sealed record CancelStorageRequest(string Id,string Device,string Task,bool Verified,string Note):IOperationRequest;
public sealed record GatewayRequest(string Warehouse,string Channel,Guid Claim,string? Task=null,bool? Success=null,
    string? Observed=null,string? Detail=null);
