using Npgsql;
using System.Text.Json.Nodes;

internal static class WorkspaceEndpoints
{
    public static void Map(RouteGroupBuilder api, NpgsqlDataSource source, bool demo, AccessGate gate)
    {
        var desk = new DeskService(source,demo);
        api.MapGet("/desk",async (HttpContext c,CancellationToken ct) =>
            Results.Json(await desk.Settings(Staff.Read(c.User),null,ct)))
            .WithSummary("读取当前工作台、个人查询与授权范围").RequireAuthorization();
        api.MapPost("/desk",async (HttpContext c,DeskChange input) =>
            Results.Json(await desk.Settings(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("保存本人视图与布局，管理员可配置岗位默认布局").RequireAuthorization();
        api.MapPost("/lookup",async (HttpContext c,DeskQuery input) =>
            Results.Json(await desk.Search(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("跨模块查询授权范围内的生产、库存与采购数据").RequireAuthorization();
        api.MapGet("/analytics",async (HttpContext c,CancellationToken ct) =>
            Results.Json(await desk.Catalog(Staff.Read(c.User),ct)))
            .WithSummary("读取本人报表设计及订阅记录").RequireAuthorization();
        api.MapPost("/analytics",async (HttpContext c, ReportEdit edit) =>
            Results.Json(await desk.ChangeReport(Staff.Read(c.User),edit,c.RequestAborted)))
            .WithSummary("保存或删除个人报表和订阅").RequireAuthorization();
        api.MapPost("/analytics/preview",async (HttpContext c, ReportDesign design,bool? export,bool? apply) =>
            Results.Json(await desk.Preview(Staff.Read(c.User),design,c.RequestAborted,export==true,apply==true)))
            .WithSummary("按业务权限分组统计和交叉分析").RequireAuthorization();
        api.MapPost("/analytics/open",async (HttpContext c, ReportDelivery delivery,bool? export,bool? apply) =>
            Results.Json(await desk.OpenDelivery(Staff.Read(c.User),delivery.Id,c.RequestAborted,export==true,apply==true)))
            .WithSummary("重新核验账号及范围并读取订阅快照").RequireAuthorization();

        var messages = new MessageInbox(source,demo);
        api.MapGet("/messages",async (HttpContext c,string? category,string? filter,int? page,string? q) =>
            Results.Json(await messages.List(Staff.Read(c.User),gate.OnSite(c),category??"",filter??"",page??0,q??"",c.RequestAborted)))
            .WithSummary("按当前岗位和数据范围读取个人消息及待办").RequireAuthorization();
        api.MapPost("/messages/read",async (HttpContext c, MessageReceipt receipt) =>
            Results.Json(await messages.Mark(Staff.Read(c.User),gate.OnSite(c),receipt,c.RequestAborted)))
            .WithSummary("仅标记当前账号可见的消息版本").RequireAuthorization();
        var preferences = new WorkspaceSettings(source,demo);
        api.MapGet("/preferences",async (HttpContext c,CancellationToken ct) =>
            Results.Json(await preferences.Run(Staff.Read(c.User),null,ct)))
            .WithSummary("读取个人常用功能和表格密度").RequireAuthorization();
        api.MapPost("/preferences",async (HttpContext c, WorkspacePreferences input) =>
            Results.Json(await preferences.Run(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("按版本更新本人界面偏好").RequireAuthorization();

        api.MapPost("/offline/closed", (HttpContext c, JsonObject body, NpgsqlDataSource db) =>
            ScopedAccess.ClosedGrants(db, Staff.Read(c.User),
                new TerminalIdentity(TerminalRequest.Browser(c), TerminalRequest.Proof(c)), demo, body, c.RequestAborted))
            .RequireAuthorization();
        api.MapGet("/state", (HttpContext c, NpgsqlDataSource db) => Workspace.State(c, db, gate)).RequireAuthorization();
        api.MapGet("/catalog", Catalog.Read).RequireAuthorization();
    }
}
