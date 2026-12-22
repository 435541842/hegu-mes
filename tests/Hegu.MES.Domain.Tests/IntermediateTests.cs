using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class IntermediateTests
{
    readonly IntermediateOutput output = new("S1", "袋", 4);

    [Fact]
    public void BoxConversionChecksBoundsAndCircularRecipes()
    {
        Assert.Equal(1, output.CaseWeight(0.25m, false));
        Assert.Equal(20, output.Packages(5));
        Assert.Throws<Rule>(() => output.CaseWeight(1, true));
        Assert.Throws<Rule>(() => output.CaseWeight(0, false));
        Assert.Throws<Rule>(() => output.Packages(0.25m));
        Assert.Throws<Rule>(() => output.Packages(2500001));
    }

    [Fact]
    public void OnlyMatchingUnexpiredAndVerifiedStockCanBeReleased()
    {
        var b = new LotBalance("W", 20, 20, 0, 0, 0, 0, 0, 20, 20, 0, 0, 0, 0, 0, null, true);
        void Check(LotBalance stock, bool expired = false, int checks = 3, string scan = "W") =>
            output.Release("待放行", scan, "W", expired, checks, 20, stock);
        Check(b);
        Assert.Throws<Rule>(() => Check(b, expired: true));
        Assert.Throws<Rule>(() => Check(b, scan: "V"));
        Assert.Throws<Rule>(() => Check(b, checks: 2));
        Assert.Throws<Rule>(() => Check(b with { Warehouse = 19 }));
        Assert.Throws<Rule>(() => Check(b with { Pending = "C" }));
        Assert.Throws<Rule>(() => Check(b with { Frozen = false }));
    }
}
