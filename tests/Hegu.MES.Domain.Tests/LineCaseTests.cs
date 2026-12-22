using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class LineCaseTests
{
    readonly LineCase open=new("a","",false);

    [Fact]
    public void RecheckAtDecisionAndRequireDifferentApprover()
    {
        Assert.Throws<Rule>(()=>open.Advance("request","b",false));
        Assert.Throws<Rule>(()=>open.Advance("request","a",true));
        var ready=open.Advance("request","a",false);
        Assert.Throws<Rule>(()=>ready.Advance("approve","a",false));
        Assert.Throws<Rule>(()=>ready.Advance("approve","b",true));
        Assert.Equal(open,ready.Advance("reject","b",true));
        Assert.Equal(open,ready.Advance("withdraw","a",true));
        var closed=ready.Advance("approve","b",false);
        Assert.True(closed.Closed);
        Assert.Throws<Rule>(()=>closed.Advance("reject","a",false));
    }

    [Fact]
    public void TakeoverMovesResponsibility()
    {
        var reassigned=open.Advance("takeover","b",true);
        Assert.Equal("b",reassigned.Owner);
        Assert.Throws<Rule>(()=>reassigned.Advance("progress","a",false));
        Assert.Equal(reassigned,reassigned.Advance("progress","b",true));
    }

    [Theory]
    [InlineData("sync",true)]
    [InlineData("report",true)]
    [InlineData("split",true)]
    [InlineData("reserve",true)]
    [InlineData("hold",false)]
    [InlineData("reconcile",false)]
    [InlineData("remedy",false)]
    [InlineData("return",false)]
    public void StopKeepsRemediationAvailable(string action,bool blocked) =>
        Assert.Equal(blocked,LineCase.SuspendedCommand(action));
}
