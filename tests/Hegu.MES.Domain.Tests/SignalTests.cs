using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class SignalTests
{
    static readonly DateTimeOffset Now=new(2026,12,17,9,0,0,TimeSpan.FromHours(8));
    [Fact] public void ZeroAndStopAreReadings()
    {
        SignalPolicy.Validate(Now,Now,0,0,false,0,null);
        SignalPolicy.Validate(Now,Now,null,null,false,null,null);
        SignalPolicy.Validate(Now,Now,null,null,null,98.765m,null);
        SignalPolicy.Validate(Now,Now,4294967295L,1,true,null,null);
    }
    [Fact] public void FaultCannotMasqueradeAsZero()
    {
        SignalPolicy.Validate(Now,Now,null,null,null,null,"通信失败");
        Assert.Throws<Rule>(()=>SignalPolicy.Validate(Now,Now,0,0,false,null,"通信失败"));
        Assert.Throws<Rule>(()=>SignalPolicy.Validate(Now,Now,null,null,null,null,null));
    }
    [Fact] public void ReplayHorizonAndClockSkew()
    {
        SignalPolicy.Validate(Now.AddDays(-30),Now,1,null,null,null,null);
        SignalPolicy.Validate(Now.AddSeconds(30),Now,1,null,null,null,null);
        Assert.Throws<Rule>(()=>SignalPolicy.Validate(Now.AddDays(-31),Now,1,null,null,null,null));
        Assert.Throws<Rule>(()=>SignalPolicy.Validate(Now.AddSeconds(31),Now,1,null,null,null,null));
    }
    [Theory]
    [InlineData(-1,0)]
    [InlineData(1,2)]
    [InlineData(1,-1)]
    [InlineData(9007199254740992L,0)]
    public void InvalidCounter(long total,long rejects)
        =>Assert.Throws<Rule>(()=>SignalPolicy.Validate(Now,Now,total,rejects,true,null,null));
    [Fact] public void NoSilentWeightRounding()
    {
        Assert.False(SignalPolicy.Weight(-1));
        Assert.False(SignalPolicy.Weight(0.0001m));
        Assert.True(SignalPolicy.Weight(0.001m));
    }
}
