namespace Hegu.MES.Domain.Tests;

using Hegu.MES.SharedKernel;

public class DeskTests
{
    [Fact]
    public void ColumnsUseStableKnownNames()
    {
        DeskPolicy.ValidateColumns(["status","code"]);
        foreach(string[]? value in new string[]?[]{null,[],["name"],["code","code"],["code","price"]})
            Assert.Throws<Rule>(()=>DeskPolicy.ValidateColumns(value));
    }

    [Fact]
    public void ScopedPositionsHaveTheirOwnWidgets()
    {
        DeskPolicy.ValidateLayout(["lines","views"],["orders"],true,k=>k=="orders");
        Assert.Throws<Rule>(()=>DeskPolicy.ValidateLayout(["charts"],[],true,_=>true));
        Assert.Throws<Rule>(()=>DeskPolicy.ValidateLayout(["links","links"],[],false,_=>true));
        Assert.Equal(403,Assert.Throws<Rule>(()=>DeskPolicy.ValidateLayout(["metrics"],["erp"],false,_=>false)).Status);
    }

    [Fact]
    public void RangesIncludeBothBoundaries()
    {
        var day=new DateOnly(2026,12,18);
        DeskPolicy.CheckRange(day,day,0,0);
        Assert.Throws<Rule>(()=>DeskPolicy.CheckRange(day,day.AddDays(-1),null,null));
        Assert.Throws<Rule>(()=>DeskPolicy.CheckRange(null,null,2,1));
        Assert.Throws<Rule>(()=>DeskPolicy.CheckRange(null,null,null,-1));
    }
}
