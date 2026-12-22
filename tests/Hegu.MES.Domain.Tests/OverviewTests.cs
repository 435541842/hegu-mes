using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class OverviewTests
{
    static readonly DateOnly Today=new(2026,12,17);
    static readonly LineDay Day=new(Today,1,120,9,1,0,5,1,0,30);
    [Theory]
    [InlineData("boxes")]
    [InlineData("shipped")]
    public void NoShortfallBeforeDayEnds(string metric)
    {
        var rule=new OverviewLimit(1,metric,1,true,121);
        Assert.False(rule.Triggered(Day,Today));
        Assert.True(rule.Triggered(Day,Today.AddDays(1)));
        Assert.False((rule with {Threshold=Day.Value(metric)!.Value}).Triggered(Day,Today.AddDays(1)));
    }
    [Fact] public void MissingWeightIsNotZero()
    {
        Assert.Equal(8.33m,Day.Loss);
        Assert.Null((Day with { Missing=1 }).Loss);
        Assert.Null((Day with { Boxes=0 }).Loss);
        Assert.False(new OverviewLimit(1,"loss",2,true,1).Triggered(Day with {Missing=1},Today));
    }
    [Theory]
    [InlineData("pending",9)]
    [InlineData("downtime",30)]
    [InlineData("failures",1)]
    public void InclusiveUpperLimit(string metric,int value)
    {
        var rule=new OverviewLimit(1,metric,1,true,value);
        Assert.True(rule.Triggered(Day,Today));
        Assert.False((rule with {Enabled=false}).Triggered(Day,Today));
        Assert.False((rule with {Line=2}).Triggered(Day,Today));
    }
    [Fact] public void StaleHandlingCannotConcealAnotherBreach()
    {
        var step=new AlertStep(Today,1,"pending",2,1,9,"已处理","admin","核对",DateTimeOffset.UtcNow);
        Assert.Equal("已处理",AlertStep.Status(step,1,9));
        Assert.Equal("待认领",AlertStep.Status(step,2,9));
        Assert.Equal("待认领",AlertStep.Status(step,1,10));
        Assert.Throws<Rule>(()=>AlertStep.Next("待认领","处理",true));
        Assert.Throws<Rule>(()=>AlertStep.Next("处理中","退回",false));
    }
    [Fact] public void ThresholdPrecision()
    {
        OverviewLimit.Validate("loss",0.01m);
        Assert.Throws<Rule>(()=>OverviewLimit.Validate("loss",0.001m));
        Assert.Throws<Rule>(()=>OverviewLimit.Validate("boxes",1.5m));
        Assert.Throws<Rule>(()=>OverviewLimit.Validate("other",1));
    }
}
