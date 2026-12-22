namespace Hegu.MES.Infrastructure;

using System.Diagnostics;

// Per-process counters. Only low-cardinality numeric metrics go to Prometheus.
internal static class Signals
{
    internal sealed record Slow(DateTimeOffset At, string Operation, long Ms, string? Trace);
    internal static readonly int[] Bounds = [5, 10, 25, 50, 100, 250, 500, 1000, 2500, 5000];
    private static readonly long[] buckets = new long[Bounds.Length + 1];
    private static readonly Queue<Slow> recent = new(30);
    private static long errors, elapsedMs, queries, slow, queryMs;

    public static void Request(int status, int ms)
    {
        if (status >= 500) Interlocked.Increment(ref errors);
        Interlocked.Add(ref elapsedMs, ms);
        int index = 0;
        while (index < Bounds.Length && ms > Bounds[index]) index++;
        Interlocked.Increment(ref buckets[index]);
    }

    public static void Query(string operation, long ms, bool delayed)
    {
        Interlocked.Increment(ref queries);
        Interlocked.Add(ref queryMs, ms);
        if (!delayed) return;
        Interlocked.Increment(ref slow);
        if (operation.Length > 80 || !operation.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) operation = "database";
        lock (recent)
        {
            if (recent.Count == 30) recent.Dequeue();
            recent.Enqueue(new(DateTimeOffset.UtcNow, operation, ms, Activity.Current?.TraceId.ToHexString()));
        }
    }

    public static Slow[] Recent() { lock (recent) return recent.Reverse().ToArray(); }
    public static long SlowCount => Interlocked.Read(ref slow);
    public static long Errors => Interlocked.Read(ref errors);
    public static long QueryCount => Interlocked.Read(ref queries);
    public static long QueryMs => Interlocked.Read(ref queryMs);
    public static long RequestMs => Interlocked.Read(ref elapsedMs);
    public static long Bucket(int i) => Interlocked.Read(ref buckets[i]);
}
