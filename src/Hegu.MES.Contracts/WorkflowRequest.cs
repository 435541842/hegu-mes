namespace Hegu.MES.Contracts;

using System.Text.Json;

public sealed record WorkflowRequest(Guid Id,string Action,string Note,string? Kind=null,int Revision=0,
    bool? Enabled=null,JsonElement? Branches=null,string? Ticket=null,string? Title=null,decimal? Amount=null,
    string? Target=null,string? Owner=null);
