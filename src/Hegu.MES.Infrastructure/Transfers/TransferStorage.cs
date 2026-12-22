namespace Hegu.MES.Infrastructure;

using Npgsql;
static class TransferStorage
{
    public static int Setting(string key, int value, int low, int high) => int.TryParse(Environment.GetEnvironmentVariable(key), out var n) ? Math.Clamp(n, low, high) : value;
    public static readonly int Slots = Setting("MES_WORKERS", 2, 1, 4), Days = Setting("MES_FILE_DAYS", 7, 1, 30);
    public static readonly string? Root = Environment.GetEnvironmentVariable("MES_TRANSFER_DIR");
    public static string FilePath(string key)
    {
        if (string.IsNullOrEmpty(Root) || !Path.IsPathFullyQualified(Root)) throw new Rule("未配置独立任务目录", 503);
        if (Path.GetFileName(key) != key || key.StartsWith('.')) throw new Rule("文件名无效");
        return Path.Combine(Root, key);
    }
    public static NpgsqlDataSource Pool(string cs, bool standby = false)
    {
        var b = new NpgsqlConnectionStringBuilder(cs) { MaxPoolSize = Slots * 3 + 3, MinPoolSize = 0, ApplicationName = "hegu-transfer", KeepAlive = 15, CommandTimeout = 300 };
        b.Remove("Target Session Attributes");
        return new NpgsqlDataSourceBuilder(b.ConnectionString).BuildMultiHost().WithTargetSession(standby ? TargetSessionAttributes.Standby : TargetSessionAttributes.ReadWrite);
    }
}
