using Npgsql;

internal static class IndustrialEndpoints
{
    public static void Map(RouteGroupBuilder api, WebApplication app, NpgsqlDataSource source, AccessGate gate)
    {
        api.MapGet("/energy",async (HttpContext c,string? month,string? meter,int? page)=>
            Results.Json(await EnergyQuery.Read(source,Staff.Read(c.User),month,meter,page??0,c.RequestAborted)))
            .WithSummary("月度用能、费率与计费预览").RequireAuthorization();
        app.MapPost("/api/v1/energy/push",async (HttpContext c,EnergyBatch batch)=>{
            if(!gate.OnSite(c))throw new Rule("能源采集仅限厂内入口",403);
            return Results.Json(await Energy.Accept(source,batch,c.Request.Headers.Authorization.ToString(),c.RequestAborted));
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(65536)).WithSummary("厂内表计批量上报").AllowAnonymous();
        api.MapGet("/telemetry",async (HttpContext c,string? machine,string? q,int? page,DateTimeOffset? before)=>
            Results.Json(await TelemetryQuery.Read(source,Staff.Read(c.User),machine??"",q??"",page??0,before,c.RequestAborted)))
            .WithSummary("设备采集状态与历史").RequireAuthorization();
        // Independent machine credential. This route does not accept a browser session in its place.
        app.MapPost("/api/v1/telemetry/push",async (HttpContext c,ReadingBatch batch)=>{
            if(!gate.OnSite(c))throw new Rule("采集仅限厂内入口",403);
            return Results.Json(await Telemetry.Accept(source,batch,c.Request.Headers.Authorization.ToString(),c.RequestAborted));
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(65536)).WithSummary("厂内设备按密钥上报样本").AllowAnonymous();

        foreach(var menu in new[]{"equipment","spares","oee"})
        {
            api.MapGet("/"+menu,async (HttpContext c,string section,string? q,int? page,string? day,string? shift,string? machine,int? line,int? days,string? due) =>
                Results.Json(await EquipmentQuery.Read(source,Staff.Read(c.User),menu,section,q??"",page??0,day??"",shift??"",machine??"",line??0,days??30,due??"",c.RequestAborted)))
                .WithSummary(AccessPolicy.Menus[menu]).RequireAuthorization();
        }
        app.MapPost("/api/v1/wms/gateway",async (HttpContext c,GatewayRequest payload)=>{
            if(!gate.OnSite(c))throw new Rule("仓储网关仅限厂内入口",403);
            return Results.Json(await StorageGateway.Exchange(source,payload,c.Request.Headers.Authorization.ToString(),
                c.RequestAborted));
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(8192)).WithSummary("厂内仓储网关领取任务和回报").AllowAnonymous();
        api.MapGet("/wms",async (HttpContext c,string section,string? q,int? page) =>
            Results.Json(await StorageQuery.Read(source,Staff.Read(c.User),section,q??"",page??0,c.RequestAborted)))
            .WithSummary("库位、托盘、拣货、盘点与周转").RequireAuthorization();
    }
}
