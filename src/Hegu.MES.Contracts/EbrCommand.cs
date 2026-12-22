namespace Hegu.MES.Contracts;

public sealed record EbrCommand(Guid Id,string Batch,string Action,int Version=0,int Step=0,
    string Digest="",string Note="",string Point="",decimal? Temperature=null,decimal? Humidity=null,
    DateTimeOffset? Observed=null);
public sealed record EbrExport(string Batch,int Version);
