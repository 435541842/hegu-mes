using Npgsql;

internal static class ManagementEndpoints
{
    public static void Map(RouteGroupBuilder api, NpgsqlDataSource source, bool demo)
    {
        api.MapGet("/group",async(HttpContext c,string? month,DateOnly? day,int? page,string? kind,string? q)=>
            Results.Json(await GroupQuery.Read(source,Staff.Read(c.User),month,day,page??0,kind??"",q??"",c.RequestAborted)))
            .WithSummary("集团组织、授权工厂汇总与跨厂单据").RequireAuthorization();

        api.MapGet("/workflow",async (HttpContext c,string? tab,string? q,int? page) =>
            Results.Json(await Workflow.Read(source,Staff.Read(c.User),demo,tab??"待我审批",q??"",page??0,c.RequestAborted)))
            .WithSummary("审批待办、流程模板与历史").RequireAuthorization();
        api.MapPost("/workflow",async (HttpContext c,WorkflowRequest input) =>
            Results.Json(await Workflow.Write(source,Staff.Read(c.User),demo,input)))
            .WithSummary("发布、提交、审批、委托、催办或撤销流程").RequireAuthorization();
        api.MapPost("/decisions",async (HttpContext c,DecisionRequest input) =>
            Results.Json(await DecisionQuery.Read(source,Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("本厂只读智能分析与经营报告").RequireAuthorization();
        api.MapGet("/overview",async (HttpContext c,DateOnly? until,int? span,int? line,int? page) =>
            Results.Json(await Overview.Read(source,Staff.Read(c.User),until,span??7,line??0,page??0,c.RequestAborted)))
            .WithSummary("运营趋势、预警与处理历史").RequireAuthorization();
        foreach(var menu in new[]{"hr","performance","payroll"})
        {
            api.MapGet("/"+menu,async (HttpContext c,string section,DateOnly? from,DateOnly? to,string? key,string? q,int? page) =>
                Results.Json(await WorkforceQuery.Read(source,Staff.Read(c.User),menu,section,from,to,key??"",q??"",page??0,c.RequestAborted)))
                .WithSummary(AccessPolicy.Menus[menu]).RequireAuthorization();
        }
        api.MapGet("/aps",async (HttpContext c,int? days,string? urgent,int? revision) =>
            Results.Json(await Scheduling.Read(source,Staff.Read(c.User),days??7,urgent??"",revision??0,c.RequestAborted)))
            .WithSummary("精细排程模拟、资源与历史方案").RequireAuthorization();
        api.MapGet("/plm",async (HttpContext c,string section,string? q,int? page,string? product,int? version) =>
            Results.Json(await DevelopmentQuery.Read(source,Staff.Read(c.User),section,q??"",page??0,product??"",version??0,c.RequestAborted)))
            .WithSummary("配方研发、试制及转产影响").RequireAuthorization();
        var lab=new LabDesk(source,demo);
        api.MapGet("/lab/standards",async(HttpContext c,string? industry,string? item,string? stage,string? q,int? page)=>
            Results.Json(await lab.Standards(Staff.Read(c.User),industry??"",item??"",stage??"",q??"",page??0,c.RequestAborted)))
            .WithSummary("行业质量标准、待审方案和版本历史").RequireAuthorization();
        api.MapPost("/lab/standards",async(HttpContext c,LabStandardRequest input)=>
            Results.Json(await lab.Design(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("编制、审批或停用行业质量标准").RequireAuthorization();
        api.MapGet("/lab/samples",async(HttpContext c,string? code,string? q,string? filter,int? page,int? before,string? standard)=>
            Results.Json(await lab.Samples(Staff.Read(c.User),code??"",q??"",filter??"",page??0,before??0,standard??"",c.RequestAborted)))
            .WithSummary("专项检验、留样与稳定性跟踪").RequireAuthorization();
        api.MapPost("/lab/samples",async(HttpContext c,LabSampleRequest input)=>
            Results.Json(await lab.Test(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("厂内专项质检、生产终审和模拟放行").RequireAuthorization();
        foreach(var menu in new[]{"qms","qstandards","qanalysis"})
        {
            api.MapGet("/"+menu,async (HttpContext c,string section,string? q,int? page) =>
                Results.Json(await QualityQuery.Read(source,Staff.Read(c.User),menu,section,q??"",page??0,c.RequestAborted)))
                .WithSummary(AccessPolicy.Menus[menu]).RequireAuthorization();
        }
    }
}
