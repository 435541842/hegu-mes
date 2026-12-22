namespace Hegu.MES.Contracts;

public sealed record AlertRequest(Guid Id, long Alert, int Revision, string Action, string Note);
