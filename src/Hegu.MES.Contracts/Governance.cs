namespace Hegu.MES.Contracts;

public sealed record AuditDecision(string Op,string Note,Guid? Id=null,long? EventId=null,
    int Revision=0,bool? Approval=null,int Threshold=0,int Retention=0);
public sealed record AuditPage(string[] Ids);
