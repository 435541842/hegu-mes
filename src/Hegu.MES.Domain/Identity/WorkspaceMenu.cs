namespace Hegu.MES.Domain;

public static class WorkspaceMenu
{
    // A shortcut grants no access. Command and data scopes are still checked at their own endpoints.
    public static bool Visible(string key, string role, AccessProfile? profile, DateTimeOffset now)
    {
        if (role == "custom")
            return AccessPolicy.Menus.ContainsKey(key) && profile?.Roles.Any(r =>
                r.Menus.Contains(key) && (r.Until == null || r.Until > now)) == true;
        return key switch
        {
            "process" => role is "warehouse" or "admin" or "leader" or "worker" or "operator" or "qc" or "viewer" or "data",
            "ebr" => role is "admin" or "leader" or "qc" or "viewer" or "worker" or "operator",
            "sop" or "andon" or "extensions" or "home" or "pda" or "orders" or "feed" or "reports" or "stock" or "ship" or "qc" or "print"
                or "trace" or "base" or "logs" or "config" => true,
            "mdm" => role is "admin" or "leader" or "data" or "viewer",
            "workflow" => role != "viewer",
            "group" or "purchase" or "delivery" or "wms" => role is "warehouse" or "admin" or "leader" or "viewer",
            "hr" => role is "admin" or "leader",
            "automation" or "payroll" or "security" => role == "admin",
            "incoming" => role is "admin" or "leader" or "warehouse" or "qc" or "viewer",
            "plm" or "qstandards" or "qms" or "qanalysis" => role is "admin" or "leader" or "qc" or "viewer",
            "equipment" or "oee" or "telemetry" => role is "admin" or "leader" or "operator" or "viewer",
            "spares" => role is "admin" or "leader" or "warehouse" or "viewer",
            "finance" or "costing" or "receivables" or "profit" or "erp" => role is "admin" or "viewer",
            "decisions" or "energy" or "overview" or "performance" or "aps" or "sourcing" or "sales"
                => role is "admin" or "leader" or "viewer",
            _ => false
        };
    }
    public static void Check(string[]? pins, string density, Func<string,bool> visible)
    {
        if (density is not ("standard" or "compact") || pins == null || pins.Length > 8 ||
            pins.Any(string.IsNullOrWhiteSpace) || pins.Distinct().Count()!=pins.Length)
            throw new Rule("请选择标准或紧凑布局，最多保存 8 个不同的常用功能");
        if (!pins.All(visible)) throw AccessProfile.Denied();
    }
}
