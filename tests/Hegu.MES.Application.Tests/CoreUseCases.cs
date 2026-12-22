using Hegu.MES.Application.Modules.Inventory;
using Hegu.MES.Application.Modules.Production;
using Hegu.MES.Application.Modules.Purchasing;
using Hegu.MES.Application.Modules.Quality;
using Hegu.MES.Contracts;
using Hegu.MES.Domain;
using Hegu.MES.SharedKernel;

namespace Hegu.MES.Application.Tests;

public class CoreUseCases
{
    sealed class Reports : IReportRepository
    {
        internal int Output;
        internal int Updates;
        public Task<decimal> CountReported(string batch) => Task.FromResult(9m);
        public Task<int> AddReport(ProductionReport report) => Task.FromResult(++Updates);
        public Task<int> IncreaseYield(string batch, int n) { Output += n; return Task.FromResult(1); }
        public Task<ReportEntry?> LockReport(string batch, string id) =>
            Task.FromResult<ReportEntry?>(new ReportEntry(id, "D", 4, true, 1));
        public Task<int> ConfirmReport(string batch, ReportEntry report) => throw new NotSupportedException();
        public Task<int> CorrectReport(string batch, ReportChange change) => Task.FromResult(++Updates);
        public Task<int> CorrectLabels(string batch, ReportChange change) => Task.FromResult(0);
    }

    [Fact]
    public async Task PendingReportDoesNotIncreaseOutput()
    {
        var reports = new Reports();
        var useCase = new BatchReporting(reports, "B", new(null, 10));
        var logged = false;
        Task Log() { logged = true; return Task.CompletedTask; }
        await Assert.ThrowsAsync<Rule>(() => useCase.Record("R", "D", "线长确认", "operator", 2, null, null, null, Log));
        Assert.False(logged);
        Assert.False(await useCase.Record("R", "D", "线长确认", "operator", 1, null, null, null, Log));
        Assert.True(logged);
        Assert.Equal(1, reports.Updates);
        Assert.Equal(0, reports.Output);
    }

    [Fact]
    public async Task PrintedLabelConflictStopsCorrectionBeforeQuantityWrites()
    {
        var reports = new Reports();
        var useCase = new BatchReporting(reports, "B", new(null, 10));
        var checks = 0;
        Task Check() { checks++; return Task.CompletedTask; }
        await Assert.ThrowsAsync<Rule>(() => useCase.Correct("R", 1, 5, 9, 0, 0, true, Check));
        Assert.Equal(1, checks);
        Assert.Equal(0, reports.Output);
        Assert.Equal(0, reports.Updates);
        await useCase.Correct("R", 1, 3, 9, 0, 0, false, Check);
        Assert.Equal(1, checks);
        Assert.Equal(-1, reports.Output);
    }

    sealed class Evidence : IQuality
    {
        internal readonly List<string> Writes = [];
        internal OpenIssue? Issue;
        public Task CheckStep(string action) => throw new NotSupportedException();
        public Task<OpenIssue?> FindIssue(string kind, string id) => Task.FromResult(Issue);
        public Task AddRemedy(string id, string issue, string measure) => throw new NotSupportedException();
        public Task AddInspection(string id, InspectionDecision decision, string photo) => Write("check");
        public Task BlockReservations() => Write("block");
        internal Task Write(string action) { Writes.Add(action); return Task.CompletedTask; }
    }

    [Fact]
    public async Task RecheckNeverReleasesOldReservations()
    {
        var store = new Evidence();
        var useCase = new InspectionWorkflow(store, new("B", "生产中"), _ => store.Write("audit"));
        await useCase.Inspect("I", "终检", "", false, null, "异常", "");
        store.Issue = new OpenIssue("I", "B", "终检", true);
        await useCase.Inspect("J", "终检", "I", true, null, "", "");
        Assert.Equal(new[] { "audit", "check", "block", "audit", "check" }, store.Writes);
    }

    sealed class Purchases : IPurchaseOrders, IReceiptStock, IPartnerDirectory
    {
        internal readonly List<string> Writes = [];
        internal PurchaseOrder Current = PurchaseOrder.Submit("PO", "M", "S", "原料库", 2, "a");
        internal bool Missing;
        public Task<PurchaseOrder> Lock(string code) => Task.FromResult(Current);
        public Task Change(PurchaseOrder order, PurchaseOrder next, string actor, string operation, string reason)
        {
            Assert.Equal(Current, order);
            Writes.Add(next.Status);
            Current = next;
            return Task.CompletedTask;
        }
        public Task Queue(string po, string lot) { Writes.Add("待检"); return Task.CompletedTask; }
        public Task CheckSupplier(string supplier) => Task.CompletedTask;
        public Task CheckDate(string material, DateOnly made) => Task.CompletedTask;
        public Task Partner(string kind, string name) => Task.CompletedTask;
        public Task<int> Receive(string lot, string mat, string supplier, DateOnly made, decimal qty, string zone)
        {
            Assert.Equal(("M", "S", "原料库"), (mat, supplier, zone));
            return Task.FromResult(Missing ? 0 : 1);
        }
    }

    [Fact]
    public async Task ReceiptMustEnterInspectionBeforePurchaseAdvances()
    {
        var store = new Purchases();
        var useCase = new PurchaseProcessing(store);
        await Assert.ThrowsAsync<Rule>(() => useCase.Decide("PO", "poApprove", "a", null, "W", "note"));
        await useCase.Decide("PO", "poApprove", "b", 1, "W", "note");
        Task Receive() => useCase.Receive("PO", "c", 2, "R", "note", "L", new(2026, 1, 1), 2, store, store);
        store.Missing = true;
        await Assert.ThrowsAsync<Rule>(Receive);
        Assert.Equal(2, store.Current.Revision);
        store.Missing = false;
        await Receive();
        await Assert.ThrowsAsync<Rule>(Receive);
        Assert.Equal(new[] { "已批准", "待检", "已收齐" }, store.Writes);
    }

    sealed class Line : ILineStock
    {
        internal readonly StockAllocation Allocation = new("A", 10, 0);
        internal int Saves;
        public Task<StockAllocation> LockAllocation(string batch, string lot, string target) => Task.FromResult(Allocation);
        public Task<bool> ActiveGrant(string aid) => Task.FromResult(false);
        public Task<string> OpenGrant(string id, string aid, int n, string lot, string actor, string batch, string terminal) =>
            Task.FromResult("");
        public Task Save(StockAllocation allocation) { Saves++; return Task.CompletedTask; }
        public Task<bool> Blocked(string aid) => throw new NotSupportedException();
        public Task<decimal> UsedAmount(string batch, string lot, string target) => throw new NotSupportedException();
        public Task<bool> WasIssued(string batch, string target, string lot) => throw new NotSupportedException();
        public Task<int> ReturnToWarehouse(string lot, decimal qty) => throw new NotSupportedException();
        public Task<bool> IsAssignedElsewhere(string batch, string lot, string target) => Task.FromResult(false);
        public Task<int> DeductWarehouse(string lot, decimal qty) => Task.FromResult(0);
        public Task<int> Issue(string id, string batch, string lot, string target, decimal qty) => throw new NotSupportedException();
    }

    [Fact]
    public async Task MissingGrantCannotCommitAReservation()
    {
        var store = new Line();
        var error = await Assert.ThrowsAsync<Rule>(() =>
            new LineStock(store).Reserve("G", new ScanMaterial("B", "L", "D", 2), "actor", "T"));
        Assert.Equal(409, error.Status);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task MissingWarehouseUpdateDoesNotIssueToLine()
    {
        var store = new Line();
        var error = await Assert.ThrowsAsync<Rule>(() =>
            new LineStock(store).Issue("I", new MaterialMovement("B", "L", "D", 2),
                new MaterialLot("M", false, false, 8), true, balance =>
                {
                    Assert.Equal(6, balance);
                    return Task.CompletedTask;
                }));
        Assert.Equal(409, error.Status);
    }
}
