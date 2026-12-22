using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class CoreModelTests
{
    [Fact]
    public void PendingReportsUseCapacityButNotConfirmedOutput()
    {
        var pending = new ReportEntry("R", "D", 3, false, 4);
        var limit = new BatchLimit(null, 10);
        Assert.Throws<Rule>(() => pending.Correct(4, 5, limit, 9, 6, 6, 6));
        var change = pending.Correct(4, 4, limit, 9, 6, 6, 6);
        Assert.Equal(1, change.Delta);
        Assert.Equal(0, change.YieldDelta);
        Assert.Equal(3, pending.Confirm(4));
        Assert.Throws<Rule>(() => pending.Confirm(3));
        Assert.Throws<Rule>(() => (pending with { Confirmed = true }).Confirm(4));
    }

    [Fact]
    public void ProductionCorrectionsPreserveLabelsAndOriginalQuantity()
    {
        var original = new ReportEntry("R", "D", 5, true, 1);
        Assert.Throws<Rule>(() => original.Correct(1, 1, default, 10, 10, 7, 5));
        Assert.Throws<Rule>(() => original.Correct(1, 1, default, 10, 10, 5, 7));
        Assert.Throws<Rule>(() => original.Correct(2, 0, default, 10, 10, 5, 5));
        var change = original.Correct(1, 0, default, 10, 10, 5, 5);
        Assert.True(change.Void);
        Assert.Equal(-5, change.YieldDelta);
        Assert.Equal(5, change.Original.Units);
    }

    [Fact]
    public void LineReturnsCannotEraseACheckedConsumption()
    {
        var move = new MaterialMovement("B", "L", "D", 1.125m);
        move.CheckRemainder(1.126m, true);
        Assert.Throws<Rule>(() => move.CheckRemainder(1.125m, true));
        Assert.Throws<Rule>(() => move.CheckRemainder(1.126m, false));
        Assert.Throws<Rule>(() => (move with { Quantity = 0.0001m }).CheckRemainder(1, true));
        var lot = new MaterialLot("M", false, false, 2);
        Assert.Equal(.875m, move.AfterIssue(lot, false));
        Assert.Throws<Rule>(() => move.AfterIssue(lot, true));
    }

    [Theory]
    [InlineData("B2", "巡检", "I", true)]
    [InlineData("B", "清场", "I", true)]
    [InlineData("B", "巡检", "I2", true)]
    [InlineData("B", "巡检", "I", false)]
    public void RecheckRequiresExactRemediedIssue(string batch, string kind, string id, bool remedied)
    {
        var check = new BatchInspection("B", "生产中");
        var issue = new OpenIssue(id, batch, kind, remedied);
        var error = Assert.Throws<Rule>(() => check.Decide(issue, "巡检", "I", true,
            new PatrolReading(true, true, true, 100), "", false));
        Assert.Equal(409, error.Status);
    }

    [Fact]
    public void FailedPatrolBlocksGrantsRegardlessOfSubmittedOverallFlag()
    {
        var check = new BatchInspection("B", "已结批");
        var reading = new PatrolReading(true, false, true, 88);
        var failure = check.Decide(null, "巡检", "", true, reading, "封口", false);
        Assert.True(failure.BlockReservations);
        var issue = new OpenIssue("I", "B", "巡检", false);
        Assert.Throws<Rule>(() => check.Decide(issue, "巡检", "", true, reading, "封口", false));
        Assert.Contains("整改", check.Remedy(issue, "I", "隔离"));
        var resolved = issue with { Remedied = true };
        Assert.Throws<Rule>(() => check.Remedy(resolved, "I", "重复"));
        Assert.True(check.Decide(resolved, "巡检", "I", null, reading with { Seal = true }, "", false).Passed);
    }

    [Fact]
    public void PhotoAndStateCannotBeSkipped()
    {
        var check = new BatchInspection("B", "待放行");
        Assert.Throws<Rule>(() => check.Decide(null, "清场", "", true, null, "", false));
        Assert.Throws<Rule>(() => new BatchInspection("B", "已放行").Decide(null, "终检", "", true, null, "", false));
        Assert.Equal(new[] { "清场", "首袋喷码" }, BatchInspection.RequiredEvidence("release", false));
        Assert.Throws<Rule>(() => BatchInspection.RequiredEvidence("feed", true).ToArray());
    }

    [Fact]
    public void PurchaseRevisionAndRemainingQuantityAdvanceTogether()
    {
        var po = PurchaseOrder.Submit("PO", "M", "厂商", "原料库", 10, "buyer");
        Assert.Throws<Rule>(() => po.Apply("poApprove", "buyer", 1));
        Assert.Throws<Rule>(() => po.Apply("poApprove", "qc", 1, 1));
        var approved = po.Apply("poApprove", "qc", 1);
        var first = approved.Apply("poReceive", "warehouse", 2, 9.999m);
        Assert.Equal((3, "部分到货", 9.999m), (first.Revision, first.Status, first.Received));
        Assert.Throws<Rule>(() => first.Apply("poReceive", "warehouse", 2, .001m));
        var last = first.Apply("poReceive", "warehouse", 3, .001m);
        Assert.Equal((4, "已收齐", 10m), (last.Revision, last.Status, last.Received));
        Assert.Equal(0, po.Received);
    }
}
