using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class PurchaseRules
{
    static PurchaseOrder Order => new("PO", "A", "A供应商", "原料库", 10, 0, "待审批", "amy", 1);

    [Fact]
    public void DifferentReviewerRequired()
    {
        Assert.Throws<Rule>(() => Order.Transition("poApprove", "amy", 1));
        Assert.Equal("已批准", Order.Transition("poApprove", "bob", 1));
        Assert.Throws<Rule>(() => Order.Transition("poCancel", "bob", 1));
        Assert.Throws<Rule>(() => Order.Transition("poReceive", "bob", 1, 1));
    }

    [Fact]
    public void LastReceiptIsAtomic()
    {
        var po = Order with { Status = "部分到货", Received = 9.999m, Revision = 3 };
        Assert.Throws<Rule>(() => po.Transition("poReceive", "amy", 2, .001m));
        Assert.Throws<Rule>(() => po.Transition("poReceive", "amy", 3, .002m));
        Assert.Equal("已收齐", po.Transition("poReceive", "amy", 3, .001m));
    }

    [Theory]
    [InlineData("已驳回")]
    [InlineData("已关闭")]
    [InlineData("已收齐")]
    [InlineData("已撤销")]
    public void ReceiptAfterClosureIsDenied(string status) =>
        Assert.Throws<Rule>(() => (Order with { Status = status }).Transition("poReceive", "amy", 1, 1));

    [Fact]
    public void OnlyConfirmedTimelySupplyCanCoverEachShortageOnce()
    {
        var today = new DateOnly(2026, 12, 17);
        Incoming[] forecast = [new("A",today.AddDays(-1),50,false),new("A",today,5,true),
            new("A",today,3,false),new("A",today.AddDays(1),4,false)];
        Assert.Equal(5m, IncomingSupply.Cover(today, forecast, [(today, 8m), (today.AddDays(1), 2m)]));
        Assert.Equal(7m, IncomingSupply.Cover(today, forecast, [(today, 2m), (today.AddDays(1), 20m)]));
    }
}
