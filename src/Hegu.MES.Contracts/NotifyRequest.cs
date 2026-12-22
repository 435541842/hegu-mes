namespace Hegu.MES.Contracts;

public sealed record DutyTargets(int Minutes, string[] Day, string[] Night);
public sealed record NoticeSpec(bool Enabled, string Template, DutyTargets[] Levels);
public sealed record PublishNotice(Guid Id, string Severity, int Revision, NoticeSpec Spec);
public sealed record RetryNotice(Guid Id, long Job, int Attempts);
