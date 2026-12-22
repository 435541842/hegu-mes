namespace Hegu.MES.Contracts;

public sealed record FreezeAction(Guid Id, long Ticket, int Revision, string Action, string Note,
    long Task = 0, string Target = "", string Device = "");
