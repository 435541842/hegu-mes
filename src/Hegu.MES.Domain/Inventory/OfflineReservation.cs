namespace Hegu.MES.Domain;

public readonly record struct GrantWindow(DateTimeOffset Issued, DateTimeOffset Expires)
{
    public DateTimeOffset Validate(DateTimeOffset? when, DateTimeOffset now, string message)
    {
        if (when is not { } at || at < Issued || at >= Expires || at > now.AddSeconds(5)) throw new Rule(message);
        return at;
    }
}

public sealed class OfflineReservation(string id, string owner, string terminal, decimal balance,
    bool blocked, GrantWindow window) : AggregateRoot<string>(id)
{
    public decimal Remaining { get; private set; } = balance;
    public void Authorize(string login, string browser, bool stop)
    {
        if (owner != login || terminal != browser) throw new Rule("仅原授权账号及终端可补传或交账");
        if (!stop && blocked) throw new Rule("预留期间发生冻结或质检异常，请主管现场核账");
    }

    // A correction can lower the batch output, but cannot change the original
    // boundary of an existing reservation. Unknown times require reconciliation.
    public bool NeedsReview(DateTimeOffset? occurred, DateTimeOffset? cutoff, DateTimeOffset now) =>
        cutoff is null || occurred is null || occurred >= cutoff || occurred < window.Issued ||
        occurred >= window.Expires || occurred > now.AddSeconds(5);

    public DateTimeOffset Consume(int count, DateTimeOffset? occurred, DateTimeOffset now, BatchLimit limit)
    {
        if (blocked) throw new Rule("预留期间发生冻结或质检异常，请主管现场核账");
        var at = window.Validate(occurred, now, "超出离线授权时间，需复核");
        limit.CheckTime(at);
        if (count != 1 || Remaining < count) throw new Rule("离线额度不足");
        Remaining -= count;
        return at;
    }

    public void CheckReconciliation(decimal actual)
    {
        if (actual < 0 || actual > Remaining || actual != decimal.Truncate(actual))
            throw new Rule("实耗须为预留范围内的整数");
    }
}
