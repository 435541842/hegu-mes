using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;

public sealed class ErpTests
{
    [Theory]
    [InlineData(1,5)]
    [InlineData(2,10)]
    [InlineData(3,20)]
    [InlineData(4,40)]
    public void Retry(int n,int seconds)=>Assert.Equal(seconds,ErpPolicy.Delay(n));
    [Fact] public void ExactAmounts()
    {
        Assert.Equal("",ErpPolicy.CheckEvidence("finance",125.02m,125.0200m,"CNY"));
        Assert.NotEmpty(ErpPolicy.CheckEvidence("finance",125.02m,125.01m,"CNY"));
        Assert.NotEmpty(ErpPolicy.CheckEvidence("finance",125.02m,125.02m,"USD"));
        Assert.NotEmpty(ErpPolicy.CheckEvidence("completion",4,null,null));
    }
    [Fact] public void CannotGrantWarehouseOrQuality()
    {
        Assert.Throws<Rule>(()=>ErpPolicy.CheckScopes(["stock"]));
        Assert.Throws<Rule>(()=>ErpPolicy.Command("release"));
        Assert.Throws<Rule>(()=>ErpPolicy.CheckScopes(["sale","sale"]));
        Assert.Equal("poCreate",ErpPolicy.Command("purchase").Action);
        Assert.Equal("planOrder",ErpPolicy.Command("work").Action);
    }
}
