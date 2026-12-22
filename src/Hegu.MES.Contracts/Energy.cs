namespace Hegu.MES.Contracts;

public sealed record MeterRequest(string Id,string Device,string Meter,string Kind,string Workshop,int Line,string? Machine,
    string Start,string? End,bool? Billing,string Point,decimal? Limit,decimal? Night,int Gap,int Revision,string Note,
    string? Digest=null,bool Disconnect=false):IOperationRequest;
public sealed record EnergyRateRequest(string Id,string Device,string Month,string Kind,decimal? Normal,decimal? Peak,
    decimal? Valley,string Hours,int Revision,string Note):IOperationRequest;
public sealed record MeterReadingRequest(string Id,string Device,string Meter,DateTimeOffset Observed,decimal? Value,
    string Note,Guid? Replace=null):IOperationRequest;
public sealed record EnergyPostRequest(string Id,string Device,string Month,int Revision,string Fingerprint,string Note):IOperationRequest;
public sealed record EnergySample(Guid Id,DateTimeOffset Observed,decimal? Value,string? Fault=null);
public sealed record EnergyBatch(string Meter,string Point,EnergySample[] Samples);
