namespace Hegu.MES.Application;

using Modules.Production;
sealed partial class CommandExecution
{
    BatchReporting Reports => new(store.Production, batch, Limit);

    async Task Reporting()
    {
        switch (action)
        {
            case "report":
                {
                    DateTimeOffset? occurred = null;
                    Running(); var n = Units; var cfg = b["config"]!;
                    if (p.Str("grant") != "")
                    {
                        var grant = p.Need("grant");
                        var g = await store.Stock.LockReportGrant(grant, batch, device, actor, p.Need("terminal"));
                        var at = Window(g).Validate(Occurrence, DateTimeOffset.UtcNow, "离线报工时间异常");
                        Limit.CheckTime(at); occurred = at.ToUniversalTime(); note = "离线 " + at.ToString("O") + " " + note;
                    }
                    var confirmed = await Reports.Record(id, device, cfg["report"]?.ToString() ?? "", role, n,
                        Measurements.Weight(p, "scrap", true), Measurements.Weight(p, "loose", true), occurred, Event);
                    logged = true;
                    if (cfg["printing"]?.ToString() == "报工打印") await Print(n, id);
                    response["confirmed"] = confirmed; break;
                }
            case "confirm":
                {
                    Running();
                    var report = p.Need("report");
                    qty = await Reports.Confirm(report, p.Str("revision") == "" ? 1 : p.Int("revision"));
                    note = report;
                    break;
                }
        }
    }
}
