namespace Hegu.MES.Contracts;

using System.Text.Json.Serialization;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LabStandardRequest(Guid Id,string Factory,string Industry,string Item,string Stage,
    int Revision,string Action,string Note,string Basis="",int KeepDays=0,LabPointInput[]? Points=null,bool Retire=false);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LabPointInput(string Category,string Name,string Method,string Unit,string Low,string High,
    string Expected,int Day,bool? Blocking);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LabSampleRequest(Guid Id,string Factory,string Code,int Revision,string Action,string Note,
    Guid? Publication=null,int Line=0,string Lot="",string Location="",string Quantity="",string Unit="",
    int Point=0,string Value="",string Evidence="",string Batch="",bool Retest=false);
