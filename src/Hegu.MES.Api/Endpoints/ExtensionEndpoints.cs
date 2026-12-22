using Npgsql;

internal static class ExtensionEndpoints
{
    public static void Map(RouteGroupBuilder api, NpgsqlDataSource source, bool demo)
    {
        var master = new MasterDataStore(source,demo);
        api.MapGet("/mdm",async(HttpContext c,string? kind,string? q,string? filter,int? page,string? code,string? local,Guid? ticket)=>
            Results.Json(await master.Read(Staff.Read(c.User),kind,q,filter,page??0,code,local,ticket,c.RequestAborted)))
            .WithSummary("主数据标准、质量评分、变更及影响分析").RequireAuthorization();
        api.MapPost("/mdm",async(HttpContext c,MasterChange input)=>
            Results.Json(await master.Change(Staff.Read(c.User),input,c.RequestAborted)))
            .WithSummary("预检、申请、复核及工厂分发与接收").RequireAuthorization();
        var automation = new AutomationStore(source,demo);
        api.MapGet("/automation",async(HttpContext c,string? flow,string? status,long? before,string? q)=>
            Results.Json(await automation.Read(Staff.Read(c.User),flow,status,before,q,c.RequestAborted)))
            .WithSummary("本厂编排方案、可用资源和执行日志").RequireAuthorization();
        api.MapPost("/automation",async(HttpContext c,AutomationEdit edit)=>
            Results.Json(await automation.Change(Staff.Read(c.User),edit,c.RequestAborted)))
            .WithSummary("模拟、发布、暂停、重试与定时补跑").RequireAuthorization();
        var forms = new ExtensionStore(source,demo);
        api.MapGet("/extensions", async (HttpContext c,string? code,int? version,string? q,long? before) =>
            Results.Json(await forms.Read(Staff.Read(c.User),code,version,q,before,c.RequestAborted)))
            .WithSummary("授权扩展菜单、配置版本与本厂单据").RequireAuthorization();
        api.MapPost("/extensions/design", async (HttpContext c, FormEdit edit) =>
            Results.Json(await forms.Change(Staff.Read(c.User),edit,c.RequestAborted)))
            .WithSummary("管理员保存、继承、发布、停用或回滚表单").RequireAuthorization();
        api.MapPost("/extensions/trial", async (HttpContext c, FormTrial trial) =>
            Results.Json(await forms.Trial(Staff.Read(c.User),trial,c.RequestAborted)))
            .WithSummary("管理员试填设计并验证规则，不发号不入账").RequireAuthorization();
        api.MapPost("/extensions/submit", async (HttpContext c, FormEntry entry) =>
            Results.Json(await forms.Submit(Staff.Read(c.User),entry,c.RequestAborted)))
            .WithSummary("厂内按当前发布版本提交扩展单据").RequireAuthorization();
    }
}
