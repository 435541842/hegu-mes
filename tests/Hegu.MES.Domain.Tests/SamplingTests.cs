using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;

public class SamplingTests
{
    readonly SamplingPlan plan=new(2,1,[new("重量","g",99,101),new("温度","℃",-4,0)]);
    [Fact] public void CountUnitsAndIncludeEndpoints()
    {
        Assert.Equal(new SampleVerdict(1,true),plan.Evaluate([[98,1],[101,-4]]));
        Assert.Equal(new SampleVerdict(2,false),plan.Evaluate([[99,1],[102,0]]));
        Assert.Equal(new SampleVerdict(0,true),plan.Evaluate([[99,0],[101,-4]]));
    }
    [Fact] public void NoEmptyValuesOrTruncatedRows()
    {
        Assert.Throws<Rule>(()=>plan.Evaluate([[99,null],[101,-4]]));
        Assert.Throws<Rule>(()=>plan.Evaluate([[99],[101,-4]]));
        Assert.Throws<Rule>(()=>plan.Evaluate([[99,0]]));
        Assert.Throws<Rule>(()=>plan.Evaluate([[99.00001m,0],[101,-4]]));
    }
    [Theory]
    [InlineData(0,0)]
    [InlineData(51,1)]
    [InlineData(1,1)]
    [InlineData(2,-1)]
    public void InvalidSample(int size,int accept)=>Assert.Throws<Rule>(()=>(plan with {Samples=size,Accept=accept}).Validate());
    [Fact] public void InvalidCharacteristics()
    {
        Assert.Throws<Rule>(()=>(plan with {Tests=[plan.Tests[0],plan.Tests[0]]}).Validate());
        Assert.Throws<Rule>(()=>(plan with {Tests=[new("重量","g",5,4)]}).Validate());
    }
    [Fact] public void ExcludePointUnderTest()
    {
        Assert.Null(ControlBand.Calculate([1,1,1,1,1]));
        Assert.Equal(new ControlBand(1,1,1,true),ControlBand.Calculate([1,1,1,1,1,10]));
        Assert.False(ControlBand.Calculate([1,2,3,2,1,2])!.Signal);
    }
}
