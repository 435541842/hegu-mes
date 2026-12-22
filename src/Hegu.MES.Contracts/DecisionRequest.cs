namespace Hegu.MES.Contracts;

public sealed record DecisionRequest(string? Question=null,int Days=7,int Line=0);
