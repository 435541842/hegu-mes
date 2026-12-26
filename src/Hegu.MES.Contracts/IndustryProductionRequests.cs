namespace Hegu.MES.Contracts;

using System.Text.Json.Serialization;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record IndustryActivation(Guid Id,string Factory,int Line,string Product,int Revision,string Action,string Note,string Industry="");

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ClearanceRequest(Guid Id,string Factory,string Batch,int Revision,string Action,string Note,string Photo,
    string Device,string Terminal,string Vessel="",int Units=0);
