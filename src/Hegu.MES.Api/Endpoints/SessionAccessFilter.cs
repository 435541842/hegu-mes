using Npgsql;

internal static class SessionAccessFilter
{
    public static void Attach(RouteGroupBuilder api, NpgsqlDataSource source)
    {
        api.AddEndpointFilter(async (ctx, next) =>
        {
            var c = ctx.HttpContext;
            if (c.Request.Headers.TryGetValue("X-Expected-User", out var expected) && expected.ToString() != c.User.Identity?.Name)
                throw new Rule("当前浏览器已切换账号，请刷新后再操作", 401);
            if (c.User.IsInRole("custom"))
            {
                var route = (c.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
                if (route is not ("/api/v1/state" or "/api/v1/offline/closed" or "/api/v1/preferences" or "/api/v1/desk" or "/api/v1/lookup" or "/api/v1/analytics" or "/api/v1/analytics/preview" or "/api/v1/analytics/open" or "/api/v1/line-cases" or "/api/v1/freezes" or "/api/v1/messages" or "/api/v1/messages/read" or "/api/v1/identity" or "/api/v1/session" or "/api/v1/login" or "/api/v1/logout")
                    && route?.StartsWith("/api/v1/actions/", StringComparison.Ordinal) != true)
                {
                    string[] menus = route switch
                    {
                        "/api/v1/weighing/preview" => ["feed"],
                        "/api/v1/mdm" => ["mdm"],
                        "/api/v1/extensions" or "/api/v1/extensions/submit" => ["extensions"],
                        "/api/v1/workflow" => ["workflow"],
                        "/api/v1/decisions" => ["decisions"],
                        "/api/v1/overview" => ["overview"],
                        "/api/v1/hr" => ["hr"],
                        "/api/v1/performance" => ["performance"],
                        "/api/v1/payroll" => ["payroll"],
                        "/api/v1/aps" => ["aps"],
                        "/api/v1/plm" => ["plm"],
                        "/api/v1/lab/samples" => ["qms"],
                        "/api/v1/lab/standards" => ["qstandards"],
                        "/api/v1/qms" => ["qms"],
                        "/api/v1/qstandards" => ["qstandards"],
                        "/api/v1/qanalysis" => ["qanalysis"],
                        "/api/v1/integration" => ["erp"],
                        "/api/v1/pda/inbox" => ["pda"],
                        "/api/v1/group" => ["group"],
                        "/api/v1/energy" => ["energy"],
                        "/api/v1/telemetry" => ["telemetry"],
                        "/api/v1/equipment" => ["equipment"],
                        "/api/v1/spares" => ["spares"],
                        "/api/v1/oee" => ["oee"],
                        "/api/v1/wms" => ["wms"],
                        "/api/v1/sales" => ["sales"],
                        "/api/v1/delivery" => ["delivery"],
                        "/api/v1/receivables" => ["receivables"],
                        "/api/v1/profit" => ["profit"],
                        "/api/v1/finance" => ["finance"],
                        "/api/v1/cost-period" => ["costing"],
                        "/api/v1/costing" => ["costing"],
                        "/api/v1/sourcing" => ["sourcing"],
                        "/api/v1/incoming" => ["incoming"],
                        "/api/v1/purchases" => ["purchase"],
                        "/api/v1/planning" => ["planning"],
                        "/api/v1/management" => ["management"],
                        "/api/v1/recalls" => ["recalls"],
                        "/api/v1/incidents" => ["incidents"],
                        "/api/v1/events" or "/api/v1/events/export" => ["logs"],
                        "/api/v1/trace/{code}" => ["trace"],
                        "/api/v1/ebr" or "/api/v1/ebr/export" => ["ebr"],
                        "/api/v1/process" or "/api/v1/process/routes" or "/api/v1/process/steps" or "/api/v1/process/industry" or "/api/v1/process/bulk" or "/api/v1/process/clearance" => ["process"],
                        "/api/v1/sop" => ["sop"],
                        "/api/v1/andon" => ["andon"],
                        "/api/v1/production-board" => ["screen", "command"],
                        "/api/v1/production-day" => ["daily", "screen", "shifts"],
                        "/api/v1/lot-ledger" => ["ledger"],
                        "/api/v1/catalog" when c.Request.Query["kind"].ToString() is "supplierReturns" or "replacements" => ["supplier"],
                        "/api/v1/catalog" when c.Request.Query["kind"].ToString() == "lots" => ["supplier", "ledger"],
                        "/api/v1/business-preview" => ["business"],
                        "/api/v1/transfers" or "/api/v1/transfers/upload" or "/api/v1/transfers/export" or "/api/v1/transfers/{key}/control" or "/api/v1/transfers/{key}/permit" or "/api/v1/transfers/{key}/file" => ["transfers"],
                        _ => throw AccessProfile.Denied()
                    };
                    string? action = route switch { "/api/v1/weighing/preview" => "feed", "/api/v1/business-preview" => "businessImport", "/api/v1/transfers/upload" => "importTask", "/api/v1/transfers/export" => "exportTask", _ => null };
                    await ScopedAccess.Demand(source, Staff.Read(c.User), menus, action, c.RequestAborted);
                }
            }
            return await next(ctx);
        });
    }
}
