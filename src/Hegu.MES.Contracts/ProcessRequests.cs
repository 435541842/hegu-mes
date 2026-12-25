namespace Hegu.MES.Contracts;

using System.Text.Json.Serialization;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RouteRequest(Guid Id,string Factory,int Line,string Product,int Revision,string Action,string Note,
    string Name="",StepInput[]? Steps=null,bool Retire=false);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StepInput(string Name,string Device,string Mode,int MinimumSeconds,ProcessLimitInput[] Limits);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProcessLimitInput(string Name,string Unit,string Min,string Target,string Max);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProcessRequest(Guid Id,string Factory,string Batch,int Revision,string Action,string Device,
    string Terminal,string Note,string[]? Values=null);
