namespace Hegu.MES.Contracts;

public sealed record LineCaseAction(Guid Id, int Line, string Action, string Note,
    long Ticket=0, int Revision=0, string Cause="", int Minutes=30);
