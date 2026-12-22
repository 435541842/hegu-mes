namespace Hegu.MES.Infrastructure;

using Npgsql;

static class ApiPool
{
    // Identify the main pool in pg_stat_activity without exposing a host name or a connection string.
    public static void Configure(NpgsqlConnectionStringBuilder options, string ceiling)
    {
        if (!string.IsNullOrWhiteSpace(ceiling))
        {
            if (!options.Pooling || !int.TryParse(ceiling, out var max) || max < 2 || max > 1024 ||
                Math.Min(options.MaxPoolSize, max) < options.MinPoolSize)
                throw new InvalidOperationException("MES_API_POOL_MAX 需为 2 到 1024 的整数，启用连接池且上限不得低于最小池大小");
            options.MaxPoolSize = Math.Min(options.MaxPoolSize, max);
        }
        if (string.IsNullOrEmpty(options.ApplicationName))
            options.ApplicationName = "hegu-api-" + Guid.NewGuid().ToString("N");
    }
}
