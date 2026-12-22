namespace Hegu.MES.Domain.Tests;

using Hegu.MES.SharedKernel;

public class ExpansionTests
{
    private static LaunchEntry State(string decision) =>
        new(ExpansionReview.Item,decision,"reviewer",true,"owner");

    [Fact]
    public void AllChecksAreRequired()
    {
        var valid=new ShiftAssessment(2,10,0,true,true,0,0,0);
        Assert.Empty(valid.Gaps());
        foreach (var gap in new[]{valid with { Feeds=0 }, valid with { Confirmed=0 }, valid with { Pending=1 },
            valid with { HandedOver=false },valid with { Matches=false },valid with { Unreleased=1 },
            valid with { Calls=1 },valid with { Stops=1 }})
            Assert.Single(gap.Gaps());
    }

    [Theory]
    [InlineData("reviewer",true,true,true,403)]
    [InlineData("owner",true,true,true,403)]
    [InlineData("other",false,true,true,409)]
    [InlineData("other",true,false,true,409)]
    [InlineData("other",true,true,false,409)]
    public void AdmissionCannotBypassSeparationAndCurrentEvidence(string actor,bool valid,bool same,bool fresh,int status)
    {
        var request=State("通过") with { Fresh=fresh };
        Assert.Equal(status,Assert.Throws<Rule>(()=>ExpansionReview.Check(request,"签核",actor,"owner",valid,same)).Status);
    }

    [Fact]
    public void ApprovalAndWithdrawal()
    {
        ExpansionReview.Check(null,"通过","reviewer","owner",true,false);
        ExpansionReview.Check(State("通过"),"签核","other","owner",true,true);
        ExpansionReview.Check(State("签核"),"撤回","other","owner",false,false);
        Assert.Throws<Rule>(()=>ExpansionReview.Check(null,"签核","other","owner",true,true));
        Assert.Throws<Rule>(()=>ExpansionReview.Check(State("签核"),"通过","other","owner",true,true));
    }

    [Fact]
    public void NoSelfReviewOrSilentDismissal()
    {
        ExpansionReview.Correct(null,"整改","reviewer",true);
        ExpansionReview.Correct(State("整改"),"提交复验","owner",true);
        Assert.Throws<Rule>(()=>ExpansionReview.Correct(State("整改"),"通过","owner",true));
        Assert.Throws<Rule>(()=>ExpansionReview.Correct(State("整改"),"提交复验","other",true));
        Assert.Throws<Rule>(()=>ExpansionReview.Correct(State("提交复验"),"通过","reviewer",true));
        ExpansionReview.Correct(State("提交复验"),"复验退回","other",true);
        ExpansionReview.Correct(State("复验退回"),"提交复验","owner",false);
    }
}
