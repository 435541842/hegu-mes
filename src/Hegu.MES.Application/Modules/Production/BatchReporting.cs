namespace Hegu.MES.Application.Modules.Production;

public interface IReportRepository
{
    Task<decimal> CountReported(string batch);
    Task<int> AddReport(ProductionReport report);
    Task<int> IncreaseYield(string batch, int n);
    Task<ReportEntry?> LockReport(string batch, string id);
    Task<int> ConfirmReport(string batch, ReportEntry report);
    Task<int> CorrectReport(string batch, ReportChange change);
    Task<int> CorrectLabels(string batch, ReportChange change);
}

internal sealed class BatchReporting(IReportRepository reports, string batch, BatchLimit limit)
{
    private static void RequireWrite(int changed)
    {
        if (changed != 1) throw new Rule("报工记录已变化，请刷新核对", 409);
    }

    internal async Task<bool> Record(string id, string device, string mode, string role, int units,
        decimal? scrap, decimal? loose, DateTimeOffset? occurred, Func<Task> audit)
    {
        var confirmed = limit.Report(mode, role, await reports.CountReported(batch) + units);
        var report = new ProductionReport(id, batch, units, confirmed, device, scrap, loose, occurred);
        await audit();
        RequireWrite(await reports.AddReport(report));
        if (confirmed) RequireWrite(await reports.IncreaseYield(batch, units));
        return confirmed;
    }

    internal async Task<int> Confirm(string id, int revision)
    {
        var entry = await reports.LockReport(batch, id) ?? throw new Rule("该笔已确认或不属于当前批次");
        int units = entry.Confirm(revision);
        RequireWrite(await reports.ConfirmReport(batch, entry));
        RequireWrite(await reports.IncreaseYield(batch, units));
        return units;
    }

    internal async Task<ReportChange> Correct(string id, int revision, int units, decimal output,
        decimal packed, decimal labeled, bool printOnReport, Func<Task> checkIncrease)
    {
        var entry = await reports.LockReport(batch, id) ?? throw new Rule("记录不存在或状态已变化", 409);
        if (entry.Revision != revision) throw new Rule("记录不存在或状态已变化", 409);
        decimal total = 0;
        if (units > entry.Units)
        {
            await checkIncrease();
            if (limit.MaxQuantity.HasValue) total = await reports.CountReported(batch);
        }
        var change = entry.Correct(revision, units, limit, total, output, packed, labeled);
        if (printOnReport && await reports.CorrectLabels(batch, change) != 1)
            throw new Rule("报工标签已打开打印或核对，不能自动改量，请现场核实标签");
        if (change.YieldDelta != 0) RequireWrite(await reports.IncreaseYield(batch, change.YieldDelta));
        RequireWrite(await reports.CorrectReport(batch, change));
        return change;
    }
}
