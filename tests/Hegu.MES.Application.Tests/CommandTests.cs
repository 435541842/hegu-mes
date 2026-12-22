using Hegu.MES.Contracts;
using Hegu.MES.Domain;
using Hegu.MES.SharedKernel;
using System.Text.Json.Nodes;

namespace Hegu.MES.Application.Tests;

public sealed class CommandTests
{
    sealed class Allocations(bool frozen) : IAllocationRepository
    {
        public List<string> Calls { get; } = [];
        public Task<StockAllocation> LockAllocation(string batch, string lot, string target)
        {
            Calls.Add($"{batch}/{lot}/{target}");
            return Task.FromResult(new StockAllocation("R", 4, 2));
        }
        public Task<bool> Blocked(string aid)
        {
            Calls.Add(aid);
            return Task.FromResult(frozen);
        }
        public Task Save(StockAllocation allocation)
        {
            Calls.Add($"save {allocation.Quantity}/{allocation.Reserved}");
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task RejectBeforeWrite()
    {
        var store = new Allocations(true);
        await Assert.ThrowsAsync<Rule>(() => new FeedMaterial(store).Execute(new("B", "L", "D", 1)));
        Assert.Equal(["B/L/D", "R"], store.Calls);
    }

    [Fact]
    public async Task SaveOnceAndKeepReservation()
    {
        var store = new Allocations(false);
        var result = await new FeedMaterial(store).Execute(new("B", "L", "D", 1));
        Assert.Equal(3, result.Remaining);
        Assert.Equal(["B/L/D", "R", "save 3/2"], store.Calls);
    }

    [Theory]
    [InlineData("库存明细", true)]
    [InlineData("出货记录", true)]
    [InlineData("客商档案", true)]
    [InlineData("操作流水", false)]
    [InlineData("报工记录", false)]
    public void WarehouseScope(string dataset, bool allowed)
    {
        var staff = new Staff("w", "warehouse", "仓管", "1", false);
        void Check() => ExportPolicy.Check(dataset, "csv", new JsonObject { ["from"] = "2026-12-01", ["to"] = "2026-12-16" }, staff);
        if (allowed) Check();
        else Assert.Equal(403, Assert.Throws<Rule>(Check).Status);
    }
}
