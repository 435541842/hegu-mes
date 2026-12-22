using System.Text.Json.Nodes;
using System.Threading.RateLimiting;

static class ErpEndpoints
{
    public static void Map(WebApplication app,RouteGroupBuilder api,AccessGate gate,IErp store)
    {
        api.MapGet("/integration",async(HttpContext c,string? client,string? status,string? q,int? page)=>
            Results.Json(await store.Monitor(Staff.Read(c.User),client??"",status??"",q??"",page??0,c.RequestAborted)))
            .RequireAuthorization().WithSummary("ERP 连接、调用历史与消息对账");
        api.MapPost("/integration/clients",async(HttpContext c,ErpClientChange change)=>
            Results.Json(await store.Change(Staff.Read(c.User),change)))
            .RequireAuthorization().WithSummary("登记或停启 ERP 接入、轮换密钥");
        api.MapPost("/integration/retry",async(HttpContext c,ErpRetry request)=>
            Results.Json(await store.Retry(Staff.Read(c.User),request)))
            .RequireAuthorization().WithSummary("复核后重新发送原消息");

        // Independent credentials, only at the factory listener. No cookie-based fallback.
        var open=app.MapGroup("/api/v1/open/{client}").AllowAnonymous();
        var limiter=PartitionedRateLimiter.Create<HttpContext,string>(c=>RateLimitPartition.GetTokenBucketLimiter(
            c.Connection.RemoteIpAddress?.ToString()??"",_=>new TokenBucketRateLimiterOptions{
                TokenLimit=120,TokensPerPeriod=60,ReplenishmentPeriod=TimeSpan.FromSeconds(1),
                AutoReplenishment=true,QueueLimit=0
            }));
        app.Lifetime.ApplicationStopped.Register(limiter.Dispose);
        open.AddEndpointFilter(ApiProtocol.Wrap);
        open.AddEndpointFilter(async (ctx,next)=>{
            var c=ctx.HttpContext;
            if(!gate.OnSite(c) || !GroupWorkflow.Code(c.Request.RouteValues["client"]?.ToString()))
                throw AccessProfile.Denied();
            using var permit=limiter.AttemptAcquire(c);
            if(!permit.IsAcquired)throw new Rule("接口调用过于频繁，请稍后再试",429);
            return await next(ctx);
        });
        open.MapPost("/submit",async(HttpContext c,string client,ErpSubmission request)=>
            Results.Json(await store.Submit(client,c.Request.Headers.Authorization.ToString(),request)))
            .WithSummary("ERP 提交档案或业务单据");
        open.MapPost("/claim",async(HttpContext c,string client)=>
            Results.Json(await store.Claim(client,c.Request.Headers.Authorization.ToString())))
            .WithSummary("领取待传业务消息");
        open.MapPost("/ack",async(HttpContext c,string client,ErpAck receipt)=>
            Results.Json(await store.Confirm(client,c.Request.Headers.Authorization.ToString(),receipt)))
            .WithSummary("回执及数量金额核对");
    }
}
