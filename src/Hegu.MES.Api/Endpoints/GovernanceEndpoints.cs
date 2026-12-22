using Npgsql;
using System.Text.Json.Nodes;

internal static class GovernanceEndpoints
{
    public static void Map(RouteGroupBuilder api, NpgsqlDataSource source, bool demo, Governance governance)
    {
        var accessAdmin = new AccessAdmin(source, demo);
        api.MapGet("/security", async (HttpContext c, CancellationToken ct) => Results.Json(await accessAdmin.Read(Staff.Read(c.User)))).WithSummary("组织角色、权限及会话").RequireAuthorization();
        api.MapPost("/security", async (HttpContext c, JsonObject body) =>
            Results.Json(new { ok = true, id = await accessAdmin.Save(Staff.Read(c.User), body) })).WithSummary("维护账号权限与安全策略").RequireAuthorization();
        api.MapGet("/governance",async (HttpContext c,string? kind,string? q,long? before,Guid? archive) =>
            Results.Json(await governance.Read(Staff.Read(c.User),kind??"",q??"",before??0,archive,c.RequestAborted)))
            .WithSummary("管理员查看本厂审计、安全预警、审批和封存批次").RequireAuthorization();
        api.MapPost("/governance",async (HttpContext c,AuditDecision input) =>
            Results.Json(await governance.Change(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("审计处置、导出复核、保留策略及归档校验").RequireAuthorization();
        api.MapPost("/events/export",async (HttpContext c,AuditPage page,bool? apply) =>
            Results.Json(await ExportGuard.Page(source,demo,Staff.Read(c.User),page,apply==true,c.RequestAborted)))
            .WithSummary("复核操作流水下载范围和授权").RequireAuthorization();
    }
}
