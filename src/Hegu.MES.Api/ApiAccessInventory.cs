using Microsoft.AspNetCore.Authorization;

// Machine integrations do their own credential and site checks. Session bootstrap endpoints
// must work before a cookie exists. No other API route may opt out of user authentication.
static class ApiAccessInventory
{
    static readonly HashSet<string> Exceptions = new(StringComparer.Ordinal)
    {
        "GET /api/v1/session", "POST /api/v1/login", "POST /api/v1/logout", "POST /api/v1/pda/activate",
        "POST /api/v1/energy/push", "POST /api/v1/telemetry/push", "POST /api/v1/wms/gateway",
        "GET /api/v1/erp/cost-vouchers", "POST /api/v1/open/{client}/submit",
        "POST /api/v1/open/{client}/claim", "POST /api/v1/open/{client}/ack"
    };

    public static void Verify(IEndpointRouteBuilder routes, ILogger log)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach(var endpoint in routes.DataSources.SelectMany(s=>s.Endpoints).OfType<RouteEndpoint>())
        {
            var path=endpoint.RoutePattern.RawText;
            if(path==null || !path.StartsWith("/api/",StringComparison.OrdinalIgnoreCase))continue;
            var methods=endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
            if(methods==null || methods.Count==0)throw new InvalidOperationException("接口缺少请求方法 "+path);
            foreach(var method in methods)
            {
                var route=method+" "+path;
                if(!seen.Add(route))throw new InvalidOperationException("接口重复 "+route);
                if(endpoint.Metadata.GetMetadata<IAllowAnonymous>()!=null)
                {
                    if(!Exceptions.Contains(route))throw new InvalidOperationException("接口未登记免会话原因 "+route);
                    allowed.Add(route);
                }
                else if(endpoint.Metadata.GetMetadata<IAuthorizeData>()==null)
                    throw new InvalidOperationException("接口未声明访问策略 "+route);
            }
        }
        if(!Exceptions.SetEquals(allowed))throw new InvalidOperationException("免会话接口清单已变化，请复核接口契约");
        log.LogInformation("已检查 {MethodRoutes} 个接口方法与 {Exceptions} 个免会话入口",seen.Count,allowed.Count);
    }
}
