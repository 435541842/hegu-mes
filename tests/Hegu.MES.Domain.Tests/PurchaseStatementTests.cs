using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class PurchaseStatementTests
{
    static PurchaseStatement Bill => new("batch", 2, true, 1.5m, 2.67m);

    [Fact]
    public void RoundOncePerOrder()
    {
        Assert.Equal(4.01m, Bill.Payable);
        Assert.Equal("已核对", Bill.Compare("batch", 2, 4.01m));
        Assert.Equal("有差异", Bill.Compare("batch", 2, 4m));
        Assert.Throws<Rule>(() => Bill.Compare("batch", 2, 4.005m));
    }

    [Fact]
    public void RequireFinalInspectionAndCurrentFigures()
    {
        Assert.Throws<Rule>(() => (Bill with { Ready = false }).Compare("batch", 2, 4m));
        Assert.Throws<Rule>(() => Bill.Compare("old", 2, 4m));
        Assert.Throws<Rule>(() => Bill.Compare("batch", 1, 4m));
    }

    [Fact]
    public void RejectedStockCanOnlyLeaveWithCleanBalance()
    {
        var item = new WarehouseLot("L","主料","原料库",1,10);
        var balance = new LotBalance("L",10,10,0,0,0,0,0,10,10,0,0,0,0,0,null,true);
        Assert.Throws<Rule>(() => item.ReturnToSupplier(1,4,balance,false));
        Assert.Throws<Rule>(() => item.ReturnToSupplier(1,4,balance with { Pending="复查" },false,true));
        item.ReturnToSupplier(1,4,balance,false,true);
        Assert.Equal(6m,item.OnHand);
    }
}
