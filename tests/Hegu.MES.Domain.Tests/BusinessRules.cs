using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public sealed class BusinessRules
{
    static readonly DateTimeOffset Start = new(2026, 12, 16, 7, 0, 0, TimeSpan.FromHours(8));
    static OfflineReservation Grant(bool blocked = false) => new("g", "user", "terminal", 2, blocked, new(Start, Start.AddMinutes(30)));

    [Fact]
    public void ReservedStockCannotBeUsedByOnlineScans()
    {
        var stock = new StockAllocation("a", 3, 0);
        stock.Reserve(2, false);
        stock.Consume(1, false);
        Assert.Throws<Rule>(() => stock.Consume(1, false));
        Assert.Equal(2, stock.Quantity);
        Assert.Equal(0, stock.Available);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void InvalidScansKeepBalance(int n, bool blocked)
    {
        var a = new StockAllocation("a", 5, 0);
        Assert.Throws<Rule>(() => a.Consume(n, blocked));
        Assert.Equal(5, a.Available);
    }

    [Fact]
    public void HandoverRequiresFullUnreservedQuantity()
    {
        var a = new StockAllocation("a", 4, 0);
        Assert.Throws<Rule>(() => a.Handover(4, "1", "1", false));
        Assert.Throws<Rule>(() => a.Handover(4, "1", "2", true));
        Assert.Throws<Rule>(() => a.Handover(3, "1", "2", false));
        a.Handover(4, "1", "2", false);
        Assert.Equal(0, a.Quantity);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1800)]
    [InlineData(1801)]
    public void ExpiryIsExclusive(int seconds)
    {
        var g = Grant();
        Assert.Throws<Rule>(() => g.Consume(1, Start.AddSeconds(seconds), Start.AddHours(1), default));
        Assert.Equal(2, g.Remaining);
    }

    [Fact]
    public void DelayedUploadUsesActualScanTime()
    {
        var g = Grant();
        g.Consume(1, Start, Start.AddHours(1), default);
        g.Consume(1, Start.AddSeconds(1799), Start.AddHours(1), default);
        Assert.Throws<Rule>(() => g.Consume(1, Start, Start.AddHours(1), default));
        Assert.Equal(0, g.Remaining);
    }

    [Fact]
    public void FrozenGrantStillAllowsStopButNotUse()
    {
        var g = Grant(true);
        g.Authorize("user", "terminal", true);
        Assert.Throws<Rule>(() => g.Authorize("user", "terminal", false));
        Assert.Throws<Rule>(() => g.Authorize("user", "other", true));
        Assert.Throws<Rule>(() => g.Consume(1, Start, Start, default));
        Assert.Throws<Rule>(() => g.CheckReconciliation(1.5m));
        Assert.Throws<Rule>(() => g.CheckReconciliation(3));
        g.CheckReconciliation(2);
    }

    [Fact]
    public void BoundaryAndPendingReporting()
    {
        var limit = new BatchLimit(Start, 10);
        Assert.Throws<Rule>(() => limit.CheckTime(Start));
        Assert.Throws<Rule>(() => limit.CanFeed(10));
        Assert.Throws<Rule>(() => limit.Report("线长统一", "worker", 10));
        Assert.Throws<Rule>(() => limit.Report("工位独立", "worker", 11));
        Assert.False(limit.Report("线长确认", "worker", 10));
        Assert.True(default(BatchLimit).Report("工位独立", "worker", 100));
    }

    [Fact]
    public void IndependentReleaseAndDispatchEvents()
    {
        var batch = new ProductionBatch("A", "生产中", 15, 0, 0, 0);
        Assert.Throws<Rule>(() => batch.Close(false, true, false, false));
        batch.Close(false, false, false, false);
        batch.Store();
        Assert.Throws<Rule>(() => batch.Pack(15, 14));
        batch.Pack(15, null);
        Assert.Throws<Rule>(() => batch.Release(1, 4));
        batch.Label(15, 15);
        Assert.Throws<Rule>(() => batch.Release(1, 3));
        Assert.Empty(batch.Events);
        batch.Release(1, 4);
        Assert.Throws<Rule>(() => batch.Release(1, 4));
        batch.Ship("S", 10);
        Assert.Throws<Rule>(() => batch.Ship("T", 6));
        Assert.Equal(10, batch.Shipped);
        Assert.Collection(batch.Events, x => Assert.IsType<BatchReleased>(x), x => Assert.IsType<BatchShipped>(x));
    }

    [Fact]
    public void RecallRequiresSeparateReviewers()
    {
        var r = new RecallCase("隔离中", "op", "", false);
        Assert.Throws<Rule>(() => r.Review("op", true));
        var confirmed = r with { Status = r.Review("qc", true), ConfirmedBy = "qc", Isolated = true };
        Assert.Throws<Rule>(() => confirmed.CheckClosure("qc"));
        confirmed.CheckClosure("other");
        Assert.Throws<Rule>(() => RecallCase.CheckRecovery(true, 3, 2, 1, 1));
    }

    [Fact]
    public void RecallAndPrintCannotBypassVerification()
    {
        var job = new PrintJob("待核实", 3, 10);
        Assert.Throws<Rule>(() => job.CheckAction("reroute", 3));
        Assert.Throws<Rule>(() => job.CheckAction("printed", 2));
        Assert.True(job.NeedsEvidence(7));
        Assert.Throws<Rule>(() => job.NeedsEvidence(11));
        Assert.Throws<Rule>(() => new InspectionResult(true, "").Check("清场", false));
        Assert.False(InspectionResult.InProcess(true, false, true, 15));
    }

    [Fact]
    public void OwnershipAndRecipe()
    {
        Assert.False(AccountPolicy.Emergency("worker", true));
        Assert.True(AccountPolicy.ShouldBlockGrants(true, "worker", "qc", false));
        Assert.Throws<Rule>(() => LinePolicy.Devices("投料=A|装箱=A"));
        Assert.Throws<Rule>(() => Recipe.Create("A,B", "1"));
        Assert.Throws<Rule>(() => new MaterialLot("A", false, true, 5).EnsureUsable(["A"]));
        Assert.Throws<Rule>(() => new WorkOrder("生产中", 100, 100).Split("原单换版"));
    }
}
