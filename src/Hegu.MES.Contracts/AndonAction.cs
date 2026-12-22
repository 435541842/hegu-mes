namespace Hegu.MES.Contracts;

public sealed record AndonAction(Guid Id,int Line,string Action,long Ticket=0,int Revision=0,
    string Device="",string Kind="",string Target="",string Note="",int Rating=0,int Minutes=0);
