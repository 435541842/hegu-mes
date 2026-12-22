using System.Text.Json.Nodes;

internal static class IdentityEndpoints
{
    static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "/api/v1/launch", "/api/v1/accounts", "/api/v1/security", "/api/v1/governance",
        "/api/v1/pda/manage", "/api/v1/operations/notifications",
        "/api/v1/actions/configure", "/api/v1/actions/groupGrant", "/api/v1/actions/groupCreate",
        "/api/v1/actions/release", "/api/v1/actions/releaseWip"
    };
    public static void Map(RouteGroupBuilder api, Accounts users, AccessGate gate, string factory)
    {
        api.AddEndpointFilter(async (ctx,next)=>{
            var c = ctx.HttpContext;
            var route = (c.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            if (route=="/api/v1/actions/{action}") route="/api/v1/actions/"+c.Request.RouteValues["action"];
            if (HttpMethods.IsPost(c.Request.Method) && route!=null && Protected.Contains(route))
                await users.RequireRecent(Staff.Read(c.User),gate.OnSite(c),c.RequestAborted);
            return await next(ctx);
        });
        api.MapGet("/identity",async(HttpContext c,CancellationToken ct)=>
            Results.Json(await users.Identity(Staff.Read(c.User),ct))).RequireAuthorization();
        api.MapPost("/identity",async(HttpContext c, JsonObject body)=>
            Results.Json(await users.ChangeIdentity(Staff.Read(c.User),gate.OnSite(c),body,factory))).RequireAuthorization();
    }
}
