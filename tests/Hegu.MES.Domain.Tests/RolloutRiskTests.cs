namespace Hegu.MES.Domain.Tests;

public sealed class RolloutRiskTests
{
    static readonly RolloutObservation Faults=new(true,true,true,true,true,true,true,true,true);

    [Theory]
    [InlineData("待审批")]
    [InlineData("待放线")]
    public void UnopenedLinesHaveNoObservationSignals(string status)
        => Assert.Empty(Faults.Evaluate(status));

    [Fact]
    public void ImminentExpiryAffectsOnlyAnObservation()
    {
        var active=Faults.Evaluate("观察中").ToArray();
        Assert.Contains(active,r=>r.Key=="expiry");
        Assert.Contains(active,r=>r.Key=="quality" && r.Severity=="严重");
        Assert.Contains(active,r=>r.Key=="stop");
        Assert.Contains(active,r=>r.Key=="andon");
        Assert.Contains(active,r=>r.Key=="station");
        Assert.Contains(active,r=>r.Key=="expired");
        Assert.Equal(active.Length,active.Select(r=>r.Key).Distinct().Count());
        Assert.DoesNotContain(Faults.Evaluate("已验收"),r=>r.Key is "expiry" or "paused" or "settle");
    }

    [Fact]
    public void PausedLineRequiresSettlementWithoutDuplicateExpiry()
    {
        var paused=Faults.Evaluate("观察暂停");
        Assert.Contains(paused,r=>r.Key=="paused" && r.Severity=="关注");
        Assert.Contains(paused,r=>r.Key=="settle" && r.Severity=="严重");
        Assert.DoesNotContain(paused,r=>r.Key is "expired" or "expiry");
    }

    [Fact]
    public void RolledBackLinesKeepOnlyUnresolvedHandoverAndQualityRisks()
        => Assert.Equal(["quality","recall","running","settle"],
            Faults.Evaluate("已回退").Select(r=>r.Key).Order().ToArray());
}
