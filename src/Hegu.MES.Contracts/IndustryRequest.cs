namespace Hegu.MES.Contracts;

using System.Text.Json.Serialization;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record IndustryRequest(Guid Id,string Factory,string Action,int Revision,string Note,
    IndustryInput? Profile=null,int Source=0);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record IndustryInput(string Code,string Mode,string Unit,string[] Options);
