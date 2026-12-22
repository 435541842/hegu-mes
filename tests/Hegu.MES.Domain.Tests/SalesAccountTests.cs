using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;

public class SalesAccountTests
{
    readonly SalesAccount account=new("甲","P",0,25m,3);

    [Fact]
    public void CompletedOrderOnlyAllowsMatchingPendingReplacements()
    {
        account.Ship("甲","P",1,1);
        Assert.Throws<Rule>(()=>account.Ship("甲","P",1,null));
        Assert.Throws<Rule>(()=>account.Ship("甲","P",1,0));
        Assert.Throws<Rule>(()=>account.Ship("乙","P",1,1));
        Assert.Throws<Rule>(()=>account.Ship("甲","Q",1,1));
        Assert.Throws<Rule>(()=>account.Ship("甲","P",0,1));
    }

    [Fact]
    public void CollectionsCheckRevisionCentsAndBalance()
    {
        account.Register("收款",25m,3);
        Assert.Throws<Rule>(()=>account.Register("收款",25m,2));
        Assert.Throws<Rule>(()=>account.Register("收款",25.01m,3));
        Assert.Throws<Rule>(()=>account.Register("收款",1.001m,3));
        Assert.Throws<Rule>(()=>account.Register("退款",1m,3));
        Assert.Throws<Rule>(()=>account.Register("收款",0m,3));
    }

    [Fact]
    public void RefundsAreLimitedToTheCreditAfterReturns()
    {
        var credit=account with { Balance=-5m };
        credit.Register("退款",5m,3);
        Assert.Throws<Rule>(()=>credit.Register("退款",5.01m,3));
        Assert.Throws<Rule>(()=>credit.Register("收款",1m,3));
        Assert.Throws<Rule>(()=>credit.Register("冲销",1m,3));
    }
}
