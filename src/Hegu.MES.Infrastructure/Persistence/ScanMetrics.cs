namespace Hegu.MES.Infrastructure;

// Fixed memory per API process. No request identifiers or business fields are retained.
internal sealed class ScanMetrics
{
    internal const int Capacity = 2048;
    internal readonly record struct Percentiles(int Samples, long P95, long P99, long Max);
    readonly record struct Duration(long Open, long Work, long Commit, long Total);
    readonly object sync = new();
    readonly Queue<Duration> transactions = new(Capacity);
    readonly Queue<long> waits = new(Capacity);
    readonly DateTimeOffset since = DateTimeOffset.UtcNow;
    long admitted, rejected, cancelled, retries, lockTimeouts, completed;

    internal void Admitted() => Interlocked.Increment(ref admitted);
    internal void Rejected() => Interlocked.Increment(ref rejected);
    internal void Cancelled() => Interlocked.Increment(ref cancelled);
    internal void Retried() => Interlocked.Increment(ref retries);
    internal void LockTimeout() => Interlocked.Increment(ref lockTimeouts);

    internal void Queue(long ms)
    {
        lock (sync)
        {
            if (waits.Count == Capacity) waits.Dequeue();
            waits.Enqueue(ms);
        }
    }

    internal void Record(long open, long work, long commit, long total)
    {
        lock (sync)
        {
            if (transactions.Count == Capacity) transactions.Dequeue();
            transactions.Enqueue(new(open, work, commit, total));
            completed++;
        }
    }

    internal static Percentiles Measure(IEnumerable<long> values)
    {
        var a = values.Order().ToArray();
        if (a.Length == 0) return default;
        return new(a.Length, a[(a.Length * 95 - 1) / 100], a[(a.Length * 99 - 1) / 100], a[^1]);
    }

    internal long Rejections => Interlocked.Read(ref rejected);
    internal long Timeouts => Interlocked.Read(ref lockTimeouts);

    internal object Snapshot()
    {
        Duration[] rows;
        long[] queue;
        long attempts;
        lock (sync)
        {
            rows = transactions.ToArray();
            queue = waits.ToArray();
            attempts = completed;
        }
        return new
        {
            since, capacity = Capacity, attempts, admitted = Interlocked.Read(ref admitted),
            rejected = Interlocked.Read(ref rejected), cancelled = Interlocked.Read(ref cancelled),
            retries = Interlocked.Read(ref retries), lockTimeouts = Interlocked.Read(ref lockTimeouts),
            queue = Measure(queue), open = Measure(rows.Select(x => x.Open)),
            work = Measure(rows.Select(x => x.Work)), commit = Measure(rows.Select(x => x.Commit)),
            total = Measure(rows.Select(x => x.Total))
        };
    }
}
