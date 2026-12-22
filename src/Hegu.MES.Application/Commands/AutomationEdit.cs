namespace Hegu.MES.Application;

public sealed record AutomationEdit(string Op,string Code,int Revision,string? Note=null,AutomationPlan? Plan=null,
    long Run=0,Dictionary<string,string>? Values=null);

