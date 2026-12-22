namespace Hegu.MES.Domain.Tests;

using Hegu.MES.SharedKernel;

public sealed class PilotTests
{
    const string Item = "作业指导与电子批档";
    static void Move(string prior,string next,string actor) =>
        LaunchReview.Check(Item,next,actor,[new LaunchEntry(Item,prior,"operator",false,"operator")],false,false);

    [Theory]
    [InlineData("整改","通过","review",409)]
    [InlineData("整改","提交复验","review",403)]
    [InlineData("复验退回","通过","operator",409)]
    [InlineData("提交复验","通过","operator",403)]
    [InlineData("提交复验","复验退回","operator",403)]
    [InlineData("提交复验","整改","review",409)]
    [InlineData("通过","提交复验","operator",409)]
    public void NoShortcuts(string prior,string next,string actor,int status) =>
        Assert.Equal(status,Assert.Throws<Rule>(()=>Move(prior,next,actor)).Status);

    [Theory]
    [InlineData("整改","提交复验","operator")]
    [InlineData("复验退回","提交复验","operator")]
    [InlineData("提交复验","通过","review")]
    [InlineData("提交复验","复验退回","review")]
    [InlineData("复验退回","整改","review")]
    public void CanResolveEvenAfterDeadline(string prior,string next,string actor) => Move(prior,next,actor);

    [Fact]
    public void NewRiskSourcesAreIndependentOfReplication()
    {
        var clear=new LaunchHealth(true,true,true,true,false,false,false,false,false);
        var cases=new[]{clear with { Frozen=true },clear with { Paused=true },
            clear with { Downtime=true },clear with { Urgent=true }};
        foreach(var demo in new[]{true,false})
            Assert.Equal(4,cases.Select(c=>Assert.Single(c.Blockers(demo))).Distinct().Count());
    }

    [Fact]
    public void FullAcceptanceNeedsEveryItemFresh()
    {
        Assert.Equal(15,LaunchReview.Items.Distinct().Count());
        Assert.Equal(10,LaunchReview.Items.Except(LaunchReview.Deferrable).Count());
        var all=LaunchReview.Items.Select(item=>new LaunchEntry(item,"通过","a",true)).ToArray();
        Assert.True(LaunchReview.Complete(all));
        foreach(var current in all)
        {
            Assert.False(LaunchReview.Complete(all.Where(e=>e!=current).ToArray()));
            Assert.False(LaunchReview.Complete(all.Select(e=>e==current?e with {Fresh=false}:e).ToArray()));
        }
    }
}
