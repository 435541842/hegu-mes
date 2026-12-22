namespace Hegu.MES.Application;

public sealed record MasterChange(string Op,Guid Id,string? Note=null,MasterRecord[]? Rows=null,
    string? Kind=null,string? Code=null,int Version=0,string? Destination=null,string? Local=null);

