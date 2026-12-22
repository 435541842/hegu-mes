namespace Hegu.MES.Infrastructure;

using System.Threading.RateLimiting;

// One gate per API pool. It never owns a database connection while queued.
// Receipt reconciliation and stop/freeze commands deliberately bypass the scan queue.
sealed class ScanAdmission(int concurrent, int queue, int waitMs, int poolMax = 0) : IDisposable
{
    private readonly ConcurrencyLimiter limiter = new(new()
    {
        PermitLimit = concurrent,
        QueueLimit = queue,
        QueueProcessingOrder = QueueProcessingOrder.OldestFirst
    });

    internal ScanMetrics Metrics { get; } = new();

    internal (int Active, long Waiting, int Limit) Usage()
    {
        var stats = limiter.GetStatistics()!;
        return (concurrent - (int)stats.CurrentAvailablePermits, stats.CurrentQueuedCount, concurrent);
    }

    public object Snapshot()
    {
        var stats = limiter.GetStatistics()!;
        return new
        {
            poolMax, concurrent, queue, waitMs, active = concurrent - stats.CurrentAvailablePermits,
            waiting = stats.CurrentQueuedCount, metrics = Metrics.Snapshot()
        };
    }

    public static ScanAdmission FromEnvironment(int maxPoolSize, bool pooling)
    {
        var reserve = TransferStorage.Setting("MES_SCAN_RESERVE", Math.Max(1, maxPoolSize / 4), 1, Math.Max(1, maxPoolSize - 1));
        var cap = Math.Max(1, maxPoolSize - reserve);
        var permits = Math.Min(cap, TransferStorage.Setting("MES_SCAN_CONCURRENCY", 48, 1, 512));
        return new ScanAdmission(permits, TransferStorage.Setting("MES_SCAN_QUEUE", permits * 2, 0, 1024),
            TransferStorage.Setting("MES_SCAN_QUEUE_MS", 1000, 50, 5000), pooling ? maxPoolSize : 0);
    }

    static Rule Busy() => new("扫码服务繁忙，请保留原操作号并核对回执", 503);

    public async ValueTask<RateLimitLease> Enter(CancellationToken cancellation = default)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            var lease = await Acquire(cancellation);
            Metrics.Admitted();
            return lease;
        }
        catch (OperationCanceledException) { Metrics.Cancelled(); throw; }
        catch (Rule) { Metrics.Rejected(); throw; }
        finally { Metrics.Queue((long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds); }
    }

    async ValueTask<RateLimitLease> Acquire(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var lease = limiter.AttemptAcquire();
        if (lease.IsAcquired) return lease;
        lease.Dispose();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(waitMs);
        try
        {
            lease = await limiter.AcquireAsync(1, deadline.Token);
            if (lease.IsAcquired) return lease;
            lease.Dispose();
            throw Busy();
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested && deadline.IsCancellationRequested) { throw Busy(); }
    }

    public void Dispose() => limiter.Dispose();
}
