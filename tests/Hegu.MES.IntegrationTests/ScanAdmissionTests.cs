using Hegu.MES.Infrastructure;
using Hegu.MES.SharedKernel;

namespace Hegu.MES.IntegrationTests;

public sealed class ScanAdmissionTests
{
    [Fact]
    public async Task FullQueueRefusesExcessWithoutLeakingAPermit()
    {
        using var gate = new ScanAdmission(1, 1, 5000);
        var active = await gate.Enter();
        var waiting = gate.Enter().AsTask();
        Assert.False(waiting.IsCompleted);
        var refusal = await Assert.ThrowsAsync<Rule>(() => gate.Enter().AsTask());
        Assert.Equal(503, refusal.Status);
        active.Dispose();
        using (await waiting) { }
        using var next = await gate.Enter();
        Assert.True(next.IsAcquired);
    }

    [Fact]
    public async Task ExpiredWaitIsRemovedBeforeNextArrival()
    {
        using var gate = new ScanAdmission(1, 1, 50);
        using (await gate.Enter())
        {
            var refusal = await Assert.ThrowsAsync<Rule>(() => gate.Enter().AsTask());
            Assert.Equal(503, refusal.Status);
        }
        using var next = await gate.Enter();
        Assert.True(next.IsAcquired);
    }

    [Fact]
    public async Task DisconnectedScannerReleasesQueuePosition()
    {
        using var gate = new ScanAdmission(1, 1, 5000);
        using var active = await gate.Enter();
        using var cancellation = new CancellationTokenSource();
        var waiting = gate.Enter(cancellation.Token).AsTask();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        var replacement = gate.Enter().AsTask();
        Assert.False(replacement.IsCompleted);
        active.Dispose();
        using var admitted = await replacement;
        Assert.True(admitted.IsAcquired);
    }

    [Fact]
    public async Task ZeroQueueStillAdmitsAnIdleScanner()
    {
        using var gate = new ScanAdmission(1, 0, 1000);
        using var first = await gate.Enter();
        Assert.True(first.IsAcquired);
        await Assert.ThrowsAsync<Rule>(() => gate.Enter().AsTask());
    }
}
