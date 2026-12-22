namespace Hegu.MES.Contracts;

public sealed record LimitInput(string Name,string Unit,decimal? Low,decimal? High);
public sealed record QualitySpecRequest(string Id,string Device,string Stage,string Item,int Version,bool? Enabled,
    int Samples,int? Accept,int Retention,LimitInput[] Tests,string Note):IOperationRequest;
public sealed record SamplingRequest(string Id,string Device,string Stage,string Target,int Revision,
    decimal?[][] Readings,string Note):IOperationRequest;
public sealed record ResolutionRequest(string Id,string Device,string Stage,string Target,int Revision,string Issue,
    string Note,string? Plan=null,string? Cause=null,string? Prevention=null,string? Owner=null,string? Due=null,
    string? Decision=null,decimal? Cost=null):IOperationRequest;
public sealed record SampleDisposalRequest(string Id,string Device,string Stage,string Target,string Note):IOperationRequest;
