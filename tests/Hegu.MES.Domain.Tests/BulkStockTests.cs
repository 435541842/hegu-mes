using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class BulkStockTests
{
    static readonly BulkStock Available=new(2m,0.4m,0.5m,false,true);

    [Theory]
    [InlineData("领用")]
    [InlineData("分装")]
    [InlineData("申请报损")]
    public void HeldStockIsReserved(string action)
    {
        Available.Move(action,1.6m);
        Assert.Throws<Rule>(()=>Available.Move(action,1.600000001m));
        Assert.Throws<Rule>(()=>Available.Move(action,0.0000000001m));
        Assert.Throws<Rule>(()=>Available.Move(action,0));
    }

    [Theory]
    [InlineData(true,true)]
    [InlineData(false,false)]
    public void BlockedLotCanReturnButCannotBeConsumed(bool expired,bool passed)
    {
        var stock=Available with {Expired=expired,Passed=passed};
        stock.Move("退回",0.5m);
        stock.Move("申请报损",1m);
        Assert.Throws<Rule>(()=>stock.Move("退回",0.51m));
        Assert.Throws<Rule>(()=>stock.Move("领用",1));
        Assert.Throws<Rule>(()=>stock.Move("分装",1));
        Assert.Throws<Rule>(()=>stock.Report(1,0.1m));
        stock.Report(-1,0.1m);
    }

    [Fact]
    public void ReportsConsumeOnlyIssuedMass()
    {
        Available.Report(5,0.1m);
        Assert.Throws<Rule>(()=>Available.Report(6,0.1m));
        Assert.Throws<Rule>(()=>Available.Report(1,0));
    }

    [Fact]
    public void ReviewAndTimeLimits()
    {
        BulkStock.Independent("a","b");
        Assert.Throws<Rule>(()=>BulkStock.Independent("a","a"));
        BulkStock.Duration(1);
        BulkStock.Duration(525600);
        Assert.Throws<Rule>(()=>BulkStock.Duration(0));
        Assert.Throws<Rule>(()=>BulkStock.Duration(525601));
    }
}
