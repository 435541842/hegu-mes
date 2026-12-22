using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.SignalR;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
string Env(string key) => Environment.GetEnvironmentVariable(key) ?? "";
if(args.Contains("--pilot-check"))
{
    Environment.ExitCode=await PilotCheck.Run(Env);
    return;
}
var demo = Env("MES_DEMO") == "1";
_ = PilotRun.Limit;
var docs = Env("MES_API_DOCS") == "1" || (demo && Env("MES_API_DOCS") == "");
StructuredLogging.Configure(builder.Logging, "Api");
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
builder.Services.AddSingleton<ICommandInputs, CommandInputs>();
builder.Services.AddSingleton<LoginValidator>();
if (docs) ApiDocs.Register(builder.Services);
var cs = Env("MES_DB");
if (cs == "") throw new Exception("请通过 scripts/start.sh 启动或配置 MES_DB");

if (args.Contains("--audit-photos"))
{
    Environment.ExitCode = await PhotoAudit.Run(cs, Env("MES_FACTORY_CODE"), Console.Out);
    return;
}
if (demo && Env("MES_TEST") == "1")
{
    cs = await SchemaMigration.CreateTestSchema(cs);
}
var factory=Env("MES_FACTORY_CODE");
if(factory!="" && factory!="MAIN")
{
    cs=await FactoryConnection.Resolve(cs,factory);
    builder.Services.AddDataProtection().SetApplicationName("Hegu.MES."+factory);
}
if (!demo && Env("MES_KEY_DIR") != "")
{
    var cert = X509CertificateLoader.LoadPkcs12FromFile(Env("MES_KEY_CERT"), Env("MES_KEY_PASSWORD"), OperatingSystem.IsMacOS() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet);
    var certificates = new List<X509Certificate2>{ cert };
    if (Env("MES_PREVIOUS_KEY_CERT")!="")
        certificates.Add(X509CertificateLoader.LoadPkcs12FromFile(Env("MES_PREVIOUS_KEY_CERT"), Env("MES_PREVIOUS_KEY_PASSWORD"),
            OperatingSystem.IsMacOS() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet));
    builder.Services.AddDataProtection().SetApplicationName(factory is "" or "MAIN"?"hegu-mes":"Hegu.MES."+factory)
        .PersistKeysToFileSystem(new DirectoryInfo(Env("MES_KEY_DIR"))).ProtectKeysWithCertificate(cert)
        .UnprotectKeysWithAnyCertificate(certificates.ToArray());
}
if (args.Contains("--audit-recovery"))
{
    if (demo || Env("MES_KEY_DIR")=="" || Env("MES_TRANSFER_DIR")=="")
        throw new InvalidOperationException("缺少独立恢复目录或证书");
    builder.Services.AddDataProtection().DisableAutomaticKeyGeneration();
    await using var auditor=builder.Build();
    await using var isolated=NpgsqlDataSource.Create(cs);
    await RecoveryAudit.Run(isolated,auditor.Services.GetRequiredService<IDataProtectionProvider>(),
        auditor.Services.GetRequiredService<Microsoft.AspNetCore.DataProtection.KeyManagement.IKeyManager>());
    Environment.ExitCode=await PhotoAudit.Run(cs,factory,Console.Out);
    return;
}
var gate = new AccessGate(demo, Env);
void ConfigureCookie(CookieAuthenticationOptions opt, string name)
{
    opt.Cookie.Name = name+(factory is "" or "MAIN"?"":"-"+factory);
    opt.Events.OnValidatePrincipal = async ctx =>
    {
        var staff = Staff.Read(ctx.Principal!);
        // Reserve after validating the cookie, before any database-backed checks.
        await CommandEndpoints.AdmitScan(ctx.HttpContext);
        if (!await ctx.HttpContext.RequestServices.GetRequiredService<Accounts>().Valid(staff,ctx.HttpContext.RequestAborted)) ctx.RejectPrincipal();
    };
    opt.Cookie.SameSite = SameSiteMode.Strict;
    opt.Cookie.HttpOnly = true;
    opt.Cookie.SecurePolicy = demo ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    opt.SlidingExpiration = false;
    opt.ExpireTimeSpan = TimeSpan.FromHours(10);
    opt.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
    opt.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
}
var auth = builder.Services.AddAuthentication("mes")
    .AddPolicyScheme("mes", null, opt => opt.ForwardDefaultSelector = c => gate.OnSite(c) ? "site" : "remote")
    .AddCookie("site", opt => ConfigureCookie(opt, demo ? "hegu_demo_v4" : "__Host-hegu-site"))
    .AddCookie("remote", opt => ConfigureCookie(opt, "__Host-hegu-remote"));
var company = new CompanyLogin(auth,Env,factory,demo,gate);
builder.Services.AddAuthorization();
builder.Services.AddSignalR();
builder.Services.AddHostedService<ChangeListener>();
var routes = new PrintRoutes(demo, Env("MES_TEST") == "1", Env("MES_PRINT_QUEUES"));
builder.Services.AddSingleton(routes);
builder.Services.AddHostedService<PrintDispatcher>();
var options = new NpgsqlConnectionStringBuilder(cs);
ApiPool.Configure(options, Env("MES_API_POOL_MAX"));
if (options.Host!.Contains(','))
{
    options.Remove("Target Session Attributes");
    builder.Services.AddSingleton(_ => new NpgsqlDataSourceBuilder(options.ConnectionString).BuildMultiHost());
    builder.Services.AddSingleton<NpgsqlDataSource>(sp => sp.GetRequiredService<NpgsqlMultiHostDataSource>().WithTargetSession(TargetSessionAttributes.ReadWrite));
}
else builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(options.ConnectionString));
builder.Services.AddSingleton(_ => ScanAdmission.FromEnvironment(options.MaxPoolSize, options.Pooling));
builder.Services.AddSingleton<IUnitOfWork>(sp => new PostgresUnitOfWork(sp.GetRequiredService<NpgsqlDataSource>(),
    routes, demo, sp.GetRequiredService<ScanAdmission>(), sp.GetRequiredService<ILogger<PostgresUnitOfWork>>()));
builder.Services.AddScoped<CommandService>();
builder.Services.AddSingleton(sp => new Accounts(sp.GetRequiredService<NpgsqlDataSource>(), demo, sp.GetRequiredService<IDataProtectionProvider>()));
var requests = new RequestWindow(TimeProvider.System);
builder.Services.AddSingleton(requests);
builder.Services.AddSingleton<OperationsMonitor>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<OperationsMonitor>());
builder.Services.AddSingleton(sp => new AlertCenter(sp.GetRequiredService<NpgsqlDataSource>(), requests, demo));
builder.Services.AddHostedService<AlertSampler>();
builder.Services.AddSingleton(_ => new NoticeChannels(factory==""?"MAIN":factory,demo,Env("MES_TEST")=="1",Env("MES_NOTIFY_TARGETS")));
builder.Services.AddSingleton(sp => new NoticeStore(sp.GetRequiredService<NpgsqlDataSource>(),sp.GetRequiredService<NoticeChannels>(),demo));
builder.Services.AddHostedService<NoticeDispatcher>(sp=>new(source:sp.GetRequiredService<NpgsqlDataSource>(),
    channels:sp.GetRequiredService<NoticeChannels>(),demo:demo,log:sp.GetRequiredService<ILogger<NoticeDispatcher>>()));
var app = builder.Build();
var source = app.Services.GetRequiredService<NpgsqlDataSource>();
await SchemaMigration.Apply(source, demo, Env);
if (args.Contains("--migrate")) { await app.DisposeAsync(); return; }
using var traces = MesTracing.Start("Api");
var identity=await FactoryConnection.Identity(source,factory);
var users = app.Services.GetRequiredService<Accounts>();
var read = new ReadModels(source);
if (demo && Env("MES_TRANSFER_DIR") == "") Environment.SetEnvironmentVariable("MES_TRANSFER_DIR", Path.GetFullPath("../../.local/transfers-" + (options.SearchPath ?? "demo")));
await using var taskPool = TransferStorage.Pool(cs);
await TransferBoundary.CheckRoot(source,factory,TransferStorage.Root);
if (demo && Env("MES_WORKER_EXTERNAL") != "1") DemoWorker.StartDemo(app, cs);
var governance=new Governance(source,demo);
app.UseProtocol(governance,gate,requests);
app.Use(async (ctx, next) =>
{
    if (!gate.Accept(ctx)) { ctx.Response.StatusCode = 403; return; }
    if (ctx.Request.Path.StartsWithSegments("/api"))
    {
        ctx.Response.Headers.CacheControl = "no-store";
        if (ctx.Request.Method != "GET" && ctx.Request.Headers["X-Mes"] != "1") { ctx.Response.StatusCode = 403; return; }
    }
    if (ctx.Request.Headers.Origin.Count > 0 && ctx.Request.Headers.Origin != $"{ctx.Request.Scheme}://{ctx.Request.Host}") { ctx.Response.StatusCode = 403; return; }
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    ctx.Response.Headers["Permissions-Policy"] = "camera=(self), microphone=(), geolocation=()";
    if (!ctx.Request.Path.StartsWithSegments("/docs"))
        ctx.Response.Headers["Content-Security-Policy"] =
            "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; media-src 'self' blob:; worker-src 'self' blob:; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    await next();
});
app.UseDefaultFiles(); app.UseStaticFiles();
app.UseAuthentication();
var pda=new PdaRegistry(source,identity.Code);
MobileEndpoints.Guard(app,pda,identity.Code);
if (docs) ApiDocs.Map(app, gate);
app.UseAuthorization();
HealthEndpoints.Map(app, source, read);
MonitoringEndpoints.Map(app, gate, app.Services.GetRequiredService<OperationsMonitor>(), app.Services.GetRequiredService<ScanAdmission>());
var api = app.MapGroup("/api/v1").RequireAuthorization();
foreach (int status in new[] { 400, 401, 403, 404, 409, 422, 503, 500 })
    api.WithMetadata(new Microsoft.AspNetCore.Mvc.ProducesResponseTypeAttribute(typeof(ApiResponse<object>), status, "application/json"));
api.AddEndpointFilter(ApiProtocol.Wrap);
api.AddEndpointFilter((ctx, next) => gate.OnSite(ctx.HttpContext) ? next(ctx) : AccessGate.RemoteFilter(ctx, next));
SessionAccessFilter.Attach(api, source);
company.Map(app);
IdentityEndpoints.Map(api,users,gate,identity.Code);
MobileEndpoints.Map(api,pda,identity.Code,demo);
ErpEndpoints.Map(app,api,gate,new ErpStore(source,routes,app.Services.GetRequiredService<ICommandInputs>()));
ExtensionEndpoints.Map(api, source, demo);
GovernanceEndpoints.Map(api, source, demo, governance);
Transfers.Map(api, gate, new TransferService(new TransferQueue(taskPool, demo), new TransferFiles()));
SessionEndpoints.Map(api, users, gate, identity, demo, docs, read, company);
WorkspaceEndpoints.Map(api, source, demo, gate);
ShopFloorEndpoints.Map(api, source, demo, read);
OperationsEndpoints.Map(api, app, source, demo, read, requests);
IndustrialEndpoints.Map(api, app, source, gate);
ManagementEndpoints.Map(api, source, demo);
CommerceEndpoints.Map(api, app, source, gate, Env, demo);
CommandEndpoints.Map(api, taskPool);
app.MapHub<Updates>("/updates").RequireAuthorization();
ApiAccessInventory.Verify(app, app.Logger);
app.Run();

public class Updates : Hub { }
