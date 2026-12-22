using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public sealed class WarehouseTests
{
    [Fact]
    public void SupplierReturnDebitsOnlyVerifiedWarehouseStock()
    {
        var stock = Stock();
        var b = new LotBalance("A", 13.25m, 13.25m, 0, 3, 0, 0, 0, 10.25m, 10.25m, 3, 2, 2, 0, 0, null, false);
        Assert.Throws<Rule>(() => stock.ReturnToSupplier(6, 1, b, false));
        Assert.Throws<Rule>(() => stock.ReturnToSupplier(7, 11, b, false));
        Assert.Throws<Rule>(() => stock.ReturnToSupplier(7, 1, b, true));
        Assert.Throws<Rule>(() => stock.ReturnToSupplier(7, 1, b with { Frozen = true }, false));
        Assert.Throws<Rule>(() => stock.ReturnToSupplier(7, 1, b with { GrantGap = 2 }, false));
        Assert.Throws<Rule>(() => stock.ReturnToSupplier(7, 1, b with { Pending = "P" }, false));
        stock.ReturnToSupplier(7, 2.125m, b, false);
        Assert.Equal(8.125m, stock.OnHand);
        var after = b with { Warehouse = stock.OnHand, Expected = stock.OnHand, SupplierReturned = 2.125m };
        after.EnsureCleared();
        Assert.Equal(0, after.Difference);
    }

    [Fact]
    public void OnlyOpenExchangesAllowBoundedReceipts()
    {
        var order = new SupplierReturn("X","S","A","换货","M","供方","冷库",3.25m);
        Assert.Equal(1.125m, order.AfterReceipt(2.125m));
        Assert.Equal(0, order.AfterReceipt(3.25m));
        Assert.Throws<Rule>(() => order.AfterReceipt(3.251m));
        Assert.Throws<Rule>(() => order.AfterReceipt(0.0001m));
        Assert.Throws<Rule>(() => (order with { Mode = "退货" }).AfterReceipt(1));
        Assert.Throws<Rule>(() => (order with { Remaining = 0 }).AfterReceipt(1));
    }

    static WarehouseLot Stock() => new("A", "主料", "原料库", 7, 10.25m);

    [Fact]
    public void CountDoesNotMutateUntilApproval()
    {
        var item = Stock();
        var count = item.Count("C", 7, 8.125m, "破袋", false);
        Assert.Equal("待确认", count.Status);
        Assert.Equal(10.25m, item.OnHand);
        Assert.Equal(-2.125m, item.Review(count, "通过"));
        Assert.Equal(8.125m, item.OnHand);
    }

    [Fact]
    public void RejectStaleOrForeignCounts()
    {
        var item = Stock();
        var count = item.Count("C", 7, 8, "清点", false);
        foreach (var changed in new[] {count with { Revision=6 }, count with { Lot="B" },
            count with { Zone="冷库" }, count with { Book=10 }})
            Assert.Equal(409, Assert.Throws<Rule>(() => item.Review(changed, "通过")).Status);
        Assert.Equal(0, item.Review(count with { Revision = 6 }, "驳回"));
        Assert.Equal(10.25m, item.OnHand);
    }

    [Fact]
    public void RequireReasonAndSinglePendingCount()
    {
        var item = Stock();
        Assert.Equal("相符", item.Count("C", 7, 10.25m, "", false).Status);
        Assert.Throws<Rule>(() => item.Count("C", 7, 0, " ", false));
        Assert.Throws<Rule>(() => item.Count("C", 7, -1, "复点", false));
        Assert.Throws<Rule>(() => item.Count("C", 7, 2.0001m, "复点", false));
        Assert.Equal(409, Assert.Throws<Rule>(() => item.Count("C", 7, 2, "复点", true)).Status);
    }

    [Fact]
    public void MoveRequiresCurrentRevisionAndCompatibleZone()
    {
        var item = Stock();
        Assert.Throws<Rule>(() => item.Move(6, "冷库"));
        Assert.Throws<Rule>(() => item.Move(7, "包材库"));
        item.Move(7, "冷库");
        Assert.Equal("冷库", item.Zone);
        Assert.Equal(10.25m, item.OnHand);
    }

    [Fact]
    public void BalancedTotalsAloneDoNotAllowRelease()
    {
        var good = new LotBalance("A", 10, 10, 0, 6, 0, 0, 2, 4, 4, 4, 1, 1, 0, 0, null, false);
        good.EnsureCleared();
        Assert.Equal(3, good.Available);
        foreach (var changed in new[] {good with {LineGap=2},good with {GrantGap=2},
            good with {Pending="C"},good with {Frozen=true},good with {Recorded=9},good with {Expected=5}})
        {
            Assert.Equal(0, changed.Difference);
            Assert.Throws<Rule>(changed.EnsureCleared);
        }
    }
}
