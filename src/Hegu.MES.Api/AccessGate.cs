using System.Net;

// Direct TLS listeners. A reverse proxy must preserve the client address at the transport layer.
sealed class AccessGate
{
    readonly bool demo;
    readonly int local, remote;
    readonly IPNetwork[] networks = [];
    public AccessGate(bool demo, Func<string, string> env)
    {
        this.demo = demo;
        if (demo) return;
        if (!int.TryParse(env("MES_LOCAL_PORT"), out local) || local is < 1 or > 65535 ||
           !int.TryParse(env("MES_REMOTE_PORT"), out remote) || remote is < 1 or > 65535 || local == remote)
            throw new InvalidOperationException("请设置不同的 MES_LOCAL_PORT 和 MES_REMOTE_PORT");
        networks = env("MES_LOCAL_NETWORKS").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => IPNetwork.Parse(s)).ToArray();
        if (networks.Length == 0 || networks.Any(n => n.PrefixLength == 0) ||
           env("ASPNETCORE_FORWARDEDHEADERS_ENABLED").Equals("true", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("须指定厂内网段并关闭转发头地址重写");
    }
    public bool OnSite(HttpContext c) => demo || c.Connection.LocalPort == local;
    public bool Accept(HttpContext c)
    {
        var peer = c.Connection.RemoteIpAddress;
        if (peer == null) return false;
        if (peer.IsIPv4MappedToIPv6) peer = peer.MapToIPv4();
        if (demo) return IPAddress.IsLoopback(peer) && c.Request.Host.Host is "localhost" or "127.0.0.1" or "[::1]";
        if (!c.Request.IsHttps) return false;
        return c.Connection.LocalPort == remote || (c.Connection.LocalPort == local && networks.Any(n => n.Contains(peer)));
    }

    // Keep new write routes local unless deliberately opened for management.
    public static readonly string[] Management = ["groupCreate","groupGrant","groupCatalog","groupImport","groupPlan","groupAccept","groupRoute","energyPost","energyRate","overviewRule","overviewAct","hrEmployee","hrSkill","hrRoster","hrRate","hrClose","hrExport","apsLine","apsPublish","plmFacts","plmCreate","plmSubmit","plmReview","plmWithdraw","qSpec","machineSave","repairAssign","spareSave","wmsRule","wmsBin","customerSave", "salesPrice", "sell", "collection", "postPayable", "payment", "invoice", "costInput", "costRun", "costPool", "costClose", "costReopen", "vendorSave", "inquire", "quote", "matchBill", "poCreate", "poApprove", "poReject", "poCancel", "poClose", "import", "material", "weight", "caseWeight", "product", "order", "configure", "schedule", "sale", "cancelSale", "planOrder", "movePlan", "capacity", "standards"];
    public static ValueTask<object?> RemoteFilter(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var c = ctx.HttpContext;
        if (!HttpMethods.IsGet(c.Request.Method))
        {
            var route = (c.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            if (route is not ("/api/v1/lab/standards" or "/api/v1/process/industry" or "/api/v1/process/routes" or "/api/v1/metrology" or "/api/v1/industry" or "/api/v1/operations/notifications" or "/api/v1/operations/notifications/retry" or "/api/v1/operations/alerts" or "/api/v1/operations/alerts/scan" or "/api/v1/identity" or "/api/v1/login" or "/api/v1/logout" or "/api/v1/preferences" or "/api/v1/desk" or "/api/v1/lookup" or "/api/v1/analytics" or "/api/v1/analytics/preview" or "/api/v1/analytics/open" or "/api/v1/messages/read" or "/api/v1/security" or "/api/v1/mdm" or "/api/v1/automation" or "/api/v1/extensions/design" or "/api/v1/extensions/trial" or "/api/v1/governance" or "/api/v1/events/export" or "/api/v1/transfers/{key}/permit" or "/api/v1/workflow" or "/api/v1/decisions" or "/api/v1/integration/retry" or "/api/v1/pda/manage" or "/api/v1/accounts" or "/api/v1/transfers/export" or "/api/v1/transfers/{key}/control") &&
              !(route == "/api/v1/actions/{action}" && Management.Contains(c.Request.RouteValues["action"]?.ToString())) &&
              !Management.Any(action => route == "/api/v1/actions/" + action))
                throw new Rule("现场业务仅限厂内入口", 403);
        }
        return next(ctx);
    }
}
