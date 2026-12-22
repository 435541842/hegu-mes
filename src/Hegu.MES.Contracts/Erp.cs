namespace Hegu.MES.Contracts;
using System.Text.Json.Nodes;

public sealed record ErpClientChange(string Code,string Action,int Revision,string Note,string? Name=null,
    string? Adapter=null,string[]? Scopes=null,bool Push=false);
public sealed record ErpRetry(Guid Id,int Revision,string Note);
public sealed record ErpSubmission(string Topic,string Reference,JsonObject Data);
public sealed record ErpAck(Guid Id,Guid Lease,bool? Accepted,string? Document=null,decimal? Qty=null,
    decimal? Amount=null,string? Currency=null,string? Error=null);
