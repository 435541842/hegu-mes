using System.Globalization;
using System.Security.Cryptography;
using System.Text;

internal static class MonitoringEndpoints
{
    public static void Map(WebApplication app, AccessGate gate, OperationsMonitor monitor, ScanAdmission scans)
    {
        var secret = Environment.GetEnvironmentVariable("MES_METRICS_TOKEN");
        if (string.IsNullOrWhiteSpace(secret)) return;
        if (secret.Length is < 32 or > 128 || !secret.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new InvalidOperationException("MES_METRICS_TOKEN 仅允许 32 至 128 位字母、数字、下划线和短横线");
        var expected = Encoding.ASCII.GetBytes("Bearer " + secret);
        app.MapGet("/metrics", (HttpContext c) =>
        {
            c.Response.Headers.CacheControl = "no-store";
            if (!gate.OnSite(c)) return Results.StatusCode(403);
            var h = c.Request.Headers.Authorization;
            if (h.Count != 1 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(h.ToString()),expected))
                return Results.StatusCode(401);
            return Results.Text(Render(monitor,scans),"text/plain; version=0.0.4; charset=utf-8");
        }).ExcludeFromDescription();
    }

    // No connection acquisition, request data or unbounded labels on the scrape path.
    static string Render(OperationsMonitor monitor, ScanAdmission scans)
    {
        var output = new StringBuilder(3400);
        void Write(string name, double? value, string type="gauge")
        {
            if (value is null || !double.IsFinite(value.Value)) return;
            output.Append("# TYPE hegu_").Append(name).Append(' ').Append(type).Append('\n')
                .Append("hegu_").Append(name).Append(' ').Append(value.Value.ToString("R",CultureInfo.InvariantCulture)).Append('\n');
        }
        output.Append("# TYPE hegu_http_duration_seconds histogram\n");
        long count = 0;
        for (var n = 0; n <= Signals.Bounds.Length; n++)
        {
            count += Signals.Bucket(n);
            var limit = n == Signals.Bounds.Length ? "+Inf" : (Signals.Bounds[n]/1000d).ToString(CultureInfo.InvariantCulture);
            output.Append("hegu_http_duration_seconds_bucket{le=\"").Append(limit).Append("\"} ").Append(count).Append('\n');
        }
        output.Append("hegu_http_duration_seconds_count ").Append(count).Append('\n');
        output.Append("hegu_http_duration_seconds_sum ").Append((Signals.RequestMs/1000d).ToString(CultureInfo.InvariantCulture)).Append('\n');
        Write("http_errors_total",Signals.Errors,"counter");
        Write("db_operations_total",Signals.QueryCount,"counter");
        Write("db_operation_seconds_total",Signals.QueryMs/1000d,"counter");
        Write("db_slow_total",Signals.SlowCount,"counter");
        var usage = scans.Usage();
        Write("scan_active",usage.Active);
        Write("scan_waiting",usage.Waiting);
        Write("scan_limit",usage.Limit);
        Write("scan_rejected_total",scans.Metrics.Rejections,"counter");
        Write("scan_lock_timeouts_total",scans.Metrics.Timeouts,"counter");
        Write("sample_failures_total",monitor.Failures,"counter");
        var sample = monitor.Latest;
        bool fresh = sample is not null && (DateTimeOffset.UtcNow-sample.At).TotalSeconds is >=0 and <=45;
        Write("sample_fresh",fresh ? 1 : 0);
        if (fresh && sample is not null)
        {
            Write("db_sessions",sample.Sessions);
            Write("db_headroom",sample.Headroom);
            Write("db_lock_waiters",sample.Locks);
            Write("db_longest_wait_seconds",sample.WaitMs/1000d);
            Write("worker_up",sample.Worker?1:0);
            Write("streaming_replicas",sample.Streaming);
            Write("process_cpu_percent",sample.Host.ProcessCpu);
            Write("process_resident_bytes",sample.Host.WorkingSet);
            Write("host_cpu_percent",sample.Host.HostCpu);
            Write("host_memory_used_percent",sample.Host.MemoryUsed);
            Write("disk_available_bytes",sample.Host.DiskFree);
            Write("disk_total_bytes",sample.Host.DiskTotal);
            Write("network_receive_bytes_per_second",sample.Host.RxPerSecond);
            Write("network_transmit_bytes_per_second",sample.Host.TxPerSecond);
        }
        return output.ToString();
    }
}
