namespace Hegu.MES.Contracts;

public sealed record LaunchRequest(Guid Id,long Revision,string Item,string Decision,string Evidence,
    string Owner="",int Hours=0,int Line=0,string Batch="",string Assessment="",RolloutCommand? Rollout=null);

public sealed record RolloutCommand(string Action,int Wave,int[] Lines,string Batch="");
