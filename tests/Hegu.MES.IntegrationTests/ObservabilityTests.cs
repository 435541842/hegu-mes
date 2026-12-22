using Hegu.MES.Infrastructure;
using System.Text.Json.Nodes;
namespace Hegu.MES.IntegrationTests;

public sealed class ObservabilityTests
{
    [Fact]
    public void ProcCpuUsesDeltasWithoutGuestDoubleCounting()
    {
        var a = HostProbe.CpuTicks("cpu  10 10 10 20 10 10 10 10 70 0");
        var b = HostProbe.CpuTicks("cpu  20 10 10 40 20 10 10 10 90 0");
        Assert.Equal(90,a.total);
        Assert.Null(HostProbe.CpuUsage(null,a));
        Assert.Null(HostProbe.CpuUsage(b,a));
        Assert.Equal(25d,HostProbe.CpuUsage(a,b));
    }

    [Fact]
    public void UnavailableMemoryIsNotZero()
    {
        Assert.Null(HostProbe.Memory([]));
        Assert.Null(HostProbe.Memory(["MemTotal: 1000 kB"]));
        Assert.Equal(80d,HostProbe.Memory(["MemTotal: 1000 kB","MemAvailable: 200 kB"]));
    }

    [Theory]
    [InlineData("http://collector.example/v1/traces")]
    [InlineData("https://user:secret@collector.example/v1/traces")]
    [InlineData("https://collector.example/v1/traces?token=x")]
    [InlineData("http://127.0.0.1:4318/v1/logs")]
    public void RejectInvalidOrUnprotectedCollectors(string input) =>
        Assert.Throws<InvalidOperationException>(()=>MesTracing.Collector(input));

    [Fact]
    public void LoopbackAndEncryptedCollectorsAreSupported()
    {
        Assert.True(MesTracing.Collector("http://127.0.0.1:4318/v1/traces").IsLoopback);
        Assert.Equal("https",MesTracing.Collector("https://otel.example/v1/traces").Scheme);
    }

    [Fact]
    public void OnlySustainedFlagsGenerateDistinctIncidents()
    {
        Assert.Empty(MonitorSignals.Evaluate(new()));
        var facts=JsonNode.Parse("""{"cpu":true,"disk":true,"exhausted":true,"slow":true,"blocked":true}""")!.AsObject();
        var events=MonitorSignals.Evaluate(facts).ToArray();
        Assert.Equal(5,events.Select(e=>e.Code).Distinct().Count());
        Assert.All(events,e=>Assert.True(e.HoldSeconds>=60));
    }
}
