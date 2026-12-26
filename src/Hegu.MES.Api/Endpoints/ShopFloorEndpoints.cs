using Npgsql;

internal static class ShopFloorEndpoints
{
    public static void Map(RouteGroupBuilder api, NpgsqlDataSource source, bool demo, ReadModels read)
    {
        api.MapGet("/recalls", async (CancellationToken ct) =>
        {
            return new ApiProtocol.Projection(await read.Recalls(ct));
        }).RequireAuthorization();

        var records=new BatchRecords(source,demo);
        api.MapGet("/ebr",async(HttpContext c,string? batch,int? version,string? section,int? page,string? q,string? before,int? line,string? phase)=>
            Results.Json(await records.Read(Staff.Read(c.User),batch??"",version??0,section??"",page??0,q??"",before??"",line??0,phase??"",c.RequestAborted)))
            .WithSummary("电子批记录、完整性与历史版本").RequireAuthorization();
        api.MapPost("/ebr",async(HttpContext c,EbrCommand input)=>
            Results.Json(await records.Apply(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("批次环境、编制、复核与归档").RequireAuthorization();
        api.MapPost("/ebr/export",async(HttpContext c,EbrExport input,bool? apply)=>
            Results.Json(await records.Export(Staff.Read(c.User),input,apply==true,c.RequestAborted)))
            .WithSummary("核验归档版本并申请批记录导出").RequireAuthorization();
        var process=new ProcessDesk(source,demo);
        api.MapGet("/process/bulk",async(HttpContext c,string? q,string? batch,int? page,int? before)=>
            Results.Json(await process.Stock(Staff.Read(c.User),q??"",batch??"",page??0,before??0,c.RequestAborted)))
            .WithSummary("料体暂存、容器、领用与质量追溯").RequireAuthorization();
        api.MapPost("/process/bulk",async(HttpContext c,BulkRequest input)=>
            Results.Json(await process.MoveBulk(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("厂内料体收发、分装、报损与复检延期").RequireAuthorization();
        api.MapGet("/process",async(HttpContext c,int? line,string? product,string? batch,string? q,int? before)=>
            Results.Json(await process.Read(Staff.Read(c.User),line??0,product??"",batch??"",q??"",before??0,c.RequestAborted)))
            .WithSummary("工艺版本、批次进度及参数履历").RequireAuthorization();
        api.MapPost("/process/industry",async(HttpContext c,IndustryActivation input)=>
            Results.Json(await process.Activate(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("按产线和产品提交、审批行业方案").RequireAuthorization();
        api.MapPost("/process/clearance",async(HttpContext c,ClearanceRequest input)=>
            Results.Json(await process.Clear(Staff.Read(c.User),new TerminalIdentity(TerminalRequest.Browser(c),TerminalRequest.Proof(c)),input,c.RequestAborted)))
            .WithSummary("厂内清洁消毒、料体容器与灌装首件确认").RequireAuthorization();
        api.MapPost("/process/routes",async(HttpContext c,RouteRequest input)=>
            Results.Json(await process.Design(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("提交、撤销、退回或发布工艺版本").RequireAuthorization();
        api.MapPost("/process/steps",async(HttpContext c,ProcessRequest input)=>
            Results.Json(await process.Execute(Staff.Read(c.User),new TerminalIdentity(TerminalRequest.Browser(c),TerminalRequest.Proof(c)),input,c.RequestAborted)))
            .WithSummary("执行工序、记录参数及异常复核").RequireAuthorization();
        var instructions=new SopDesk(source,demo);
        api.MapGet("/sop",async(HttpContext c,int? line,string? batch,string? device,long? doc,string? q,long? before,long? history,bool? omitMedia)=>
            Results.Json(await instructions.Read(Staff.Read(c.User),line??0,batch??"",device??"",doc??0,q??"",before??0,history??0,omitMedia??false,c.RequestAborted)))
            .WithSummary("作业指导书、当前批次执行和记录").RequireAuthorization();
        api.MapPost("/sop",async(HttpContext c,SopCommand input)=>
            Results.Json(await instructions.Apply(Staff.Read(c.User),new TerminalIdentity(TerminalRequest.Browser(c),TerminalRequest.Proof(c)),input,c.RequestAborted)))
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(18000000))
            .WithSummary("编制、审批、扫码签收、步骤和首件确认").RequireAuthorization();
        var andon = new AndonDesk(source,demo);
        api.MapGet("/andon",async (HttpContext c,int? line,long? ticket,long? before,string? filter,string? kind,int? days,long? older) =>
            Results.Json(await andon.Read(Staff.Read(c.User),new TerminalIdentity(TerminalRequest.Browser(c),TerminalRequest.Proof(c)),
                line??0,ticket??0,before??0,filter??"active",kind??"",days??7,older??0,c.RequestAborted)))
            .WithSummary("安灯协同队列、处置记录和响应统计").RequireAuthorization();
        api.MapPost("/andon",async (HttpContext c,AndonAction input) =>
            Results.Json(await andon.Apply(Staff.Read(c.User),new TerminalIdentity(TerminalRequest.Browser(c),TerminalRequest.Proof(c)),
                input,c.RequestAborted))).WithSummary("发起安灯呼叫、派单、响应、处理、评价和时限设置").RequireAuthorization();

        var lineCases = new LineCaseDesk(source,demo);
        api.MapGet("/line-cases",async (HttpContext c,bool? history,int? line,long? before,long? ticket,int? older,bool? summary) =>
            Results.Json(await lineCases.Read(Staff.Read(c.User),history??false,line??0,before??0,ticket??0,older??0,summary??false,c.RequestAborted)))
            .WithSummary("现场异常、停线及复产记录").RequireAuthorization();
        api.MapPost("/line-cases",async (HttpContext c,LineCaseAction input) =>
            Results.Json(await lineCases.Apply(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("停线、整改、申请及独立复产审批").RequireAuthorization();

        var freezes = new FreezeDesk(source,demo);
        api.MapGet("/freezes",async (HttpContext c,bool? history,long? before,long? ticket,long? eventBefore,string? lot,bool? summary) =>
            Results.Json(await freezes.Read(Staff.Read(c.User), history??false,before??0,ticket??0,eventBefore??0,lot??"",summary??false,c.RequestAborted)))
            .WithSummary("现场冻结进度、签收及交接记录").RequireAuthorization();
        api.MapPost("/freezes",async (HttpContext c,FreezeAction input) =>
            Results.Json(await freezes.Apply(Staff.Read(c.User),new TerminalIdentity(TerminalRequest.Browser(c),TerminalRequest.Proof(c)),input,c.RequestAborted)))
            .WithSummary("现场停投签收、交接、解冻申请与驳回").RequireAuthorization();


        api.MapGet("/management", Management.Read).RequireAuthorization();
        api.MapGet("/production-board", async (HttpContext c, CancellationToken ct) =>
            Results.Json(await ProductionBoard.Read(source,Staff.Read(c.User),demo,ct)))
            .RequireAuthorization().WithSummary("生产日看板、停线时限与最近班次设备效率");
        api.MapGet("/production-day", async (string? day, NpgsqlDataSource db) => new ApiProtocol.Projection(await ProductionDay.Read(day, db))).RequireAuthorization();
        api.MapGet("/corrections/{batch}", async (string batch, string? search, string kind, string? before, NpgsqlDataSource db) => Results.Json(await Corrections.Read(batch, search, kind, before, db))).RequireAuthorization();
        api.MapGet("/incidents", async (NpgsqlDataSource db) => new ApiProtocol.Projection(await Pilot.Read(db))).RequireAuthorization();
        api.MapGet("/lot-ledger", async (string lot, string? before, int? size, HttpContext c) =>
            await LotLedgerQuery.Read(source, lot, before, size ?? 30, c.RequestAborted))
            .WithSummary("按物料批号对账与分页流水").RequireAuthorization();
        api.MapGet("/events", Workspace.Events).RequireAuthorization();
        api.MapGet("/trace/{code}", async (string code,CancellationToken ct) =>
        {
            return new ApiProtocol.Projection(await read.Trace(code,ct));
        }).RequireAuthorization();
        api.MapGet("/photos/{id}", async (string id,CancellationToken ct) =>
        {
            return await read.Photo(id,ct) is byte[] b ? Results.File(b, "image/jpeg") : Results.NotFound();
        }).RequireAuthorization();
    }
}
