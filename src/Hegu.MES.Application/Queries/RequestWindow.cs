namespace Hegu.MES.Application;

// One process serves one factory. Only server-defined route templates and server trace IDs enter this ring.
public sealed class RequestWindow(TimeProvider time)
{
    public const int Capacity = 8192, SlowMs = 1000;
    static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    public sealed record Sample(DateTimeOffset At, string Route, int Status, int Ms, string Trace);
    public sealed record Summary(int Count, int P95, int Errors, int Slow, int Denied);
    public sealed record RouteStats(string Route, Summary Stats);
    public sealed record Slice(DateTimeOffset At, int Count, int Errors);
    public sealed record Report(Summary Total, DateTimeOffset Since, bool Truncated, int Limit, int Threshold,
        Slice[] Trend, RouteStats[] Routes, Sample[] Incidents);

    readonly Queue<Sample> samples = new(Capacity);
    readonly DateTimeOffset started = time.GetUtcNow();
    DateTimeOffset? dropped;

    public void Observe(string template, int status, int milliseconds, string trace)
    {
        lock (samples)
        {
            if (samples.Count == Capacity) dropped = samples.Dequeue().At;
            samples.Enqueue(new(time.GetUtcNow(), template, status, milliseconds, trace));
        }
    }

    static Summary Measure(Sample[] rows)
    {
        var durations = rows.Select(x => x.Ms).Order().ToArray();
        return new(rows.Length, rows.Length == 0 ? 0 : durations[(rows.Length * 95 - 1) / 100],
            rows.Count(x => x.Status >= 500), rows.Count(x => x.Ms >= SlowMs), rows.Count(x => x.Status == 403));
    }

    public Report Snapshot()
    {
        Sample[] rows;
        DateTimeOffset now, cutoff;
        bool truncated;
        lock (samples)
        {
            now = time.GetUtcNow();
            cutoff = now - Window;
            truncated = dropped > cutoff;
            rows = samples.ToArray();
        }
        rows = rows.Where(x => x.At > cutoff && x.At <= now).ToArray();
        var trend = Enumerable.Range(0, 10).Select(i =>
        {
            var from = cutoff.AddMinutes(i);
            var part = rows.Where(x => x.At > from && x.At <= from.AddMinutes(1)).ToArray();
            return new Slice(from, part.Length, part.Count(x => x.Status >= 500));
        }).ToArray();
        var routes = rows.GroupBy(x => x.Route).Select(g => new RouteStats(g.Key, Measure(g.ToArray())))
            .OrderByDescending(x => x.Stats.Errors).ThenByDescending(x => x.Stats.P95)
            .ThenByDescending(x => x.Stats.Count).ToArray();
        var incidents = rows.Reverse().Where(x => x.Status >= 500 || x.Status == 403 || x.Ms >= SlowMs).Take(30).ToArray();
        var since = truncated && rows.Length > 0 ? rows[0].At : started > cutoff ? started : cutoff;
        return new(Measure(rows), since, truncated, Capacity, SlowMs, trend, routes, incidents);
    }
}
