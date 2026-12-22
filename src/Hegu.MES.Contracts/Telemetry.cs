namespace Hegu.MES.Contracts;

public record BindRequest(string Id,string Device,string Machine,int Revision,bool? Enabled,
    string Protocol,string Point,string? Digest,int TimeoutSeconds,decimal? Low,decimal? High,string Note):IOperationRequest;
public record Reading(Guid Id, DateTimeOffset Observed,long? Total=null,long? Rejects=null,
    bool? Running=null,decimal? Grams=null,string? Fault=null);
public record ReadingBatch(string Machine,string Protocol,string Point,Reading[] Samples);
