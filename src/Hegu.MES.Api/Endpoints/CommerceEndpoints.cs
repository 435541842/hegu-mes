using Npgsql;
using System.Text.Json.Nodes;

internal static class CommerceEndpoints
{
    public static void Map(RouteGroupBuilder api, WebApplication app, NpgsqlDataSource source, AccessGate gate, Func<string, string> Env, bool demo)
    {
        foreach(var menu in new[]{"sales","delivery","receivables","profit"})
        {
            api.MapGet("/"+menu,async (HttpContext c,string section,string? q,int? page) =>
                Results.Json(await SalesQuery.Read(source,Staff.Read(c.User),menu,section,q??"",page??0,c.RequestAborted)))
                .WithSummary(AccessPolicy.Menus[menu]).RequireAuthorization();
        }
        api.MapGet("/finance", async (HttpContext c, string section, string? q,int? page) =>
            Results.Json(await FinanceQuery.Read(source,Staff.Read(c.User),false,section,q??"",page??0,"",c.RequestAborted)))
            .WithSummary("应付、凭证及供应商账龄").RequireAuthorization();
        api.MapGet("/cost-period",async (HttpContext c,string? month,int? page,int? history)=>
            Results.Json(await PeriodQuery.Read(source,Staff.Read(c.User),month,page??0,history??0,c.RequestAborted)))
            .WithSummary("月度费用、分摊结果和凭证").RequireAuthorization();
        app.MapGet("/api/v1/erp/cost-vouchers",async (HttpContext c,long? after,int? limit)=>{
            if(!gate.OnSite(c))throw new Rule("仅限厂内财务接口",403);
            c.Response.Headers.CacheControl="no-store";
            return Results.Json(await PeriodQuery.Export(source,Env("MES_ERP_COST_DIGEST"),c.Request.Headers.Authorization.ToString(),
                after??0,limit??50,c.RequestAborted));
        }).WithSummary("厂内 ERP 读取结转和冲销凭证").AllowAnonymous();
        api.MapGet("/costing", async (HttpContext c,string section,string? q,int? page,string? run) =>
            Results.Json(await FinanceQuery.Read(source,Staff.Read(c.User),true,section,q??"",page??0,run??"",c.RequestAborted)))
            .WithSummary("工单、批次成本及核算资料").RequireAuthorization();
        api.MapGet("/pda/inbox",async(HttpContext c,CancellationToken ct)=>Results.Json(await PurchaseQuery.Inbox(source,Staff.Read(c.User),ct)))
            .RequireAuthorization().WithSummary("移动端待审批与待收货");
        api.MapGet("/sourcing", async (HttpContext c, string section, string? q, int? page) =>
            Results.Json(await SourcingQuery.Read(source, Staff.Read(c.User), section, q ?? "", page ?? 0, false, c.RequestAborted)))
            .WithSummary("供应商、询价比价、价格历史、绩效及对账").RequireAuthorization();
        api.MapGet("/incoming", async (HttpContext c, string? section, string? q, int? page) =>
            Results.Json(await SourcingQuery.Read(source, Staff.Read(c.User), section ?? "待检", q ?? "", page ?? 0, true, c.RequestAborted)))
            .WithSummary("来料检验队列及判定记录").RequireAuthorization();
        api.MapGet("/purchases", async (HttpContext c, string? q, string? status, int? page) =>
            Results.Json(await PurchaseQuery.Read(source, Staff.Read(c.User), q ?? "", status ?? "", page ?? 0, c.RequestAborted)))
            .WithSummary("采购单、到货及审批历史").RequireAuthorization();
        api.MapGet("/planning", async (HttpContext c, int? days) =>
        {
            if (Staff.Read(c.User).Role is not ("admin" or "leader" or "viewer" or "warehouse" or "qc" or "custom"))
                throw new Rule("当前岗位无生产计划权限", 403);
            return Results.Json(await PlanningQuery.Read(source, days ?? 7, c.RequestAborted));
        }).WithSummary("销售排产、齐套检查及物料需求").RequireAuthorization();

        api.MapPost("/business-preview", async (JsonObject body, HttpContext c) =>
        {
            var staff = Staff.Read(c.User);
            var result = await BusinessImport.Preview(source, staff, demo, body, c.RequestAborted);
            return Results.Json(result);
        }).RequireAuthorization();
    }
}
