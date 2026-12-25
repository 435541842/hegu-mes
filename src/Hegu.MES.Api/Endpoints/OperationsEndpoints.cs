using Npgsql;
using System.Text.Json.Nodes;
using System.Text.Json;

internal static class OperationsEndpoints
{
    public static void Map(RouteGroupBuilder api, WebApplication app, NpgsqlDataSource source, bool demo, ReadModels read, RequestWindow requests)
    {
        var metrology = new MetrologyDesk(source,demo);
        api.MapGet("/metrology", async (HttpContext c,string? q) =>
            Results.Json(await metrology.Policies(Staff.Read(c.User),q,null,c.RequestAborted)))
            .WithSummary("查询本厂物料计量规则").RequireAuthorization();
        api.MapPost("/metrology", async (HttpContext c,MeasurePolicyRequest input) =>
            Results.Json(await metrology.Policies(Staff.Read(c.User),null,input,c.RequestAborted)))
            .WithSummary("设置物料公差和包装换算").RequireAuthorization();
        api.MapPost("/weighing/preview", async (HttpContext c,WeighingQuery input) =>
            Results.Json(await metrology.Preview(Staff.Read(c.User),new TerminalIdentity(TerminalRequest.Browser(c),TerminalRequest.Proof(c)),input,c.RequestAborted)))
            .WithSummary("厂内预览本批配方、电子秤和精密称量").RequireAuthorization();
        var industries = new IndustryStore(source,demo);
        api.MapGet("/industry",async (HttpContext c,int? before) =>
            Results.Json(await industries.Read(Staff.Read(c.User),before??0,c.RequestAborted)))
            .WithSummary("本厂行业模板、当前生产规则及配置历史").RequireAuthorization();
        api.MapPost("/industry",async (HttpContext c,IndustryRequest input) =>
            Results.Json(await industries.Change(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("提交、复核或恢复本厂行业方案").RequireAuthorization();
        var launch = new LaunchAcceptance(source,demo);
        api.MapGet("/launch",async (HttpContext c,long? before) =>
            Results.Json(await launch.Run(Staff.Read(c.User),null,c.RequestAborted,before??0)))
            .WithSummary("本厂上线验收及业务阻断项").RequireAuthorization();
        api.MapPost("/launch",async (HttpContext c,LaunchRequest input) =>
            Results.Json(await launch.Run(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("厂内登记验收、独立签核或撤回").RequireAuthorization();
        api.MapGet("/launch/purchase",async (HttpContext c,string po) =>
            Results.Json(await LaunchTrace.Read(source,Staff.Read(c.User),po,c.RequestAborted)))
            .WithSummary("本厂采购单跨模块联查").RequireAuthorization();
        var notices = app.Services.GetRequiredService<NoticeStore>();
        api.MapGet("/operations/notifications",async (HttpContext c,string? status,long? alert,long? before,long? job) =>
            Results.Json(await notices.Read(Staff.Read(c.User),status??"",alert??0,before??0,job??0,c.RequestAborted)))
            .WithSummary("通知策略、值班目标和发送记录").RequireAuthorization();
        api.MapPost("/operations/notifications",async (HttpContext c,PublishNotice input) =>
            Results.Json(await notices.Publish(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("发布本厂通知策略").RequireAuthorization();
        api.MapPost("/operations/notifications/retry",async (HttpContext c,RetryNotice input) =>
            Results.Json(await notices.Retry(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("确认重发失败通知").RequireAuthorization();
        api.MapGet("/operations/rollout-review",async (HttpContext c,int? days,long? pilot,int? wave,
            int? line,string? kind,long? before,int? revision) =>
            Results.Json(await RolloutReviews.Read(source,Staff.Read(c.User),demo,days??30,pilot??0,wave??0,
                line??0,kind??"",before??0,revision??0,c.RequestAborted)))
            .WithSummary("本厂灰度风险复盘和逐线整改跟踪").RequireAuthorization();
        var alerts = app.Services.GetRequiredService<AlertCenter>();
        api.MapGet("/operations/alerts", async (HttpContext c, string? tab, string? severity, string? q,
            long? before, long? alert, int? older, bool? rollout) =>
            Results.Json(await alerts.Read(Staff.Read(c.User),tab ?? "未关闭",severity ?? "",q ?? "",before ?? 0,
                alert ?? 0,older ?? 0,c.RequestAborted,rollout==true)))
            .WithSummary("本厂运维告警与处理历史").RequireAuthorization();
        api.MapPost("/operations/alerts", async (HttpContext c, AlertRequest input) =>
            Results.Json(await alerts.Handle(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("认领、接管、处理或独立复核运维告警").RequireAuthorization();
        api.MapPost("/operations/alerts/scan", async (HttpContext c) =>
        {
            if (!c.User.IsInRole("admin")) throw AccessProfile.Denied();
            await alerts.Scan(c.RequestAborted);
            return Results.Json(new { scanned = true });
        }).WithSummary("立即复查本厂运维信号").RequireAuthorization();
        api.MapGet("/operations", async (HttpContext c) =>
        {
            if (!c.User.IsInRole("admin")) throw new Rule("仅管理员可查看运行状态", 403);
            var status = JsonNode.Parse(await read.Operations(c.RequestAborted))!.AsObject();
            status["recovery"] = JsonSerializer.SerializeToNode(RecoveryHealth.Load(), JsonSerializerOptions.Web);
            status["telemetry"] = await app.Services.GetRequiredService<OperationsMonitor>().Report(c.RequestAborted);
            status["scanCapacity"] = JsonSerializer.SerializeToNode(app.Services.GetRequiredService<ScanAdmission>().Snapshot(), JsonSerializerOptions.Web);
            status["performance"] = JsonSerializer.SerializeToNode(requests.Snapshot(), JsonSerializerOptions.Web);
            return Results.Json(status);
        }).RequireAuthorization();
    }
}
