using Hegu.MES.Infrastructure;
using Hegu.MES.SharedKernel;
using System.Text.Json;
using Npgsql;

namespace Hegu.MES.IntegrationTests;

public class CapacityTests
{
    [Theory]
    [InlineData("12", 12)]
    [InlineData("300", 40)]
    [InlineData("", 40)]
    public void BudgetNeverRaisesExistingPoolLimit(string value, int expected)
    {
        var options = new NpgsqlConnectionStringBuilder { MaxPoolSize = 40 };
        ApiPool.Configure(options, value);
        Assert.Equal(expected, options.MaxPoolSize);
        Assert.StartsWith("hegu-api-", options.ApplicationName);
        var name = options.ApplicationName;
        ApiPool.Configure(options, value);
        Assert.Equal(name, options.ApplicationName);
    }

    [Theory]
    [InlineData("8")]
    [InlineData("0")]
    [InlineData("12x")]
    [InlineData("1025")]
    public void InvalidBudgetFailsAtStartup(string value)
    {
        var options = new NpgsqlConnectionStringBuilder { MinPoolSize = 10 };
        Assert.Throws<InvalidOperationException>(() => ApiPool.Configure(options, value));
    }

    [Fact]
    public void SamplesAreBoundedButTotalsIncludeOlderRequests()
    {
        var metrics = new ScanMetrics();
        Assert.Equal(0, ScanMetrics.Measure([]).Samples);
        var p = ScanMetrics.Measure(Enumerable.Range(1,100).Select(x => (long)x));
        Assert.Equal(95, p.P95);
        Assert.Equal(99, p.P99);
        metrics.Record(9999,0,0,9999);
        Parallel.For(0, ScanMetrics.Capacity, i => metrics.Record(1,2,3,6));
        var data = JsonSerializer.SerializeToElement(metrics.Snapshot(), JsonSerializerOptions.Web);
        Assert.Equal(ScanMetrics.Capacity + 1, data.GetProperty("attempts").GetInt32());
        Assert.Equal(ScanMetrics.Capacity, data.GetProperty("total").GetProperty("samples").GetInt32());
        Assert.Equal(1, data.GetProperty("open").GetProperty("max").GetInt32());
    }

    [Fact]
    public async Task AdmissionReportsQueueAndSeparatesRefusalFromDisconnect()
    {
        using var gate = new ScanAdmission(1,1,5000);
        using var active = await gate.Enter();
        using var cancel = new CancellationTokenSource();
        var queued = gate.Enter(cancel.Token).AsTask();
        JsonElement Read() => JsonSerializer.SerializeToElement(gate.Snapshot(), JsonSerializerOptions.Web);
        Assert.Equal(1, Read().GetProperty("waiting").GetInt32());
        await Assert.ThrowsAsync<Rule>(() => gate.Enter().AsTask());
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        var data = Read();
        Assert.Equal(1, data.GetProperty("active").GetInt32());
        Assert.Equal(0, data.GetProperty("waiting").GetInt32());
        foreach (var key in new[]{"admitted","rejected","cancelled"})
            Assert.Equal(1, data.GetProperty("metrics").GetProperty(key).GetInt32());
    }
}
