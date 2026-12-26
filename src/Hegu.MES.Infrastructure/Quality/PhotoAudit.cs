namespace Hegu.MES.Infrastructure;

using IsolationLevel = System.Data.IsolationLevel;
using CommandBehavior = System.Data.CommandBehavior;
using System.Text.Json;
using Npgsql;

// Run against a restored factory database before upgrading. Do not start
// workers, create a schema, or write a "verified" flag onto legacy evidence.
internal static class PhotoAudit
{
    internal static async Task<int> Run(string connection, string factory, TextWriter output)
    {
        if (factory is not ("" or "MAIN"))
            connection = await FactoryConnection.Resolve(connection, factory);
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        var db = new Db(conn);
        await db.Exec("set transaction read only");
        var site = await db.Scalar("select site from group_identity");
        if (site != (factory == "" ? "MAIN" : factory))
            throw new InvalidOperationException("工厂标识与配置不一致");
        var industry=await db.Exists("select 1 where to_regclass('industry_logs') is not null");
        await using var cmd = new NpgsqlCommand("""
            select id,batch,kind,details->'photoEvidence'->>'sha256',octet_length(photo),
                   case when octet_length(photo)<=2250000 then photo end
            from inspections where photo is not null or kind in ('清场','首袋喷码')
            """ + (industry ? """

            union all
            select operation::text,batch,action,evidence->>'sha256',octet_length(photo),
                   case when octet_length(photo)<=2250000 then photo end
            from industry_logs where action in ('清场','首件')
            """ : ""), conn);
        int checkedCount = 0, missingDigest = 0, invalid = 0;
        await using (var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess))
        {
            while (await reader.ReadAsync())
            {
                checkedCount++;
                var id = reader.GetString(0);
                var batch = reader.GetString(1);
                var kind = reader.GetString(2);
                var digest = reader.IsDBNull(3) ? null : reader.GetString(3);
                var bytes = reader.IsDBNull(4) ? 0 : reader.GetInt32(4);
                if (digest == null) missingDigest++;
                string? problem = null;
                if (bytes == 0) problem = "missing";
                else if (bytes > 2_250_000) problem = "oversize";
                else
                {
                    try
                    {
                        var info = await InspectionPhoto.Verify(reader.GetFieldValue<byte[]>(5));
                        if (digest != null && digest != info.Str("sha256")) problem = "digest-mismatch";
                    }
                    catch (Rule e) when (e.Status == 422) { problem = "invalid-jpeg"; }
                }
                if (problem == null) continue;
                invalid++;
                await output.WriteLineAsync(JsonSerializer.Serialize(new { site, batch, id, kind, problem }));
            }
        }
        await tx.RollbackAsync();
        await output.WriteLineAsync(JsonSerializer.Serialize(new { site, checkedCount, missingDigest, invalid }));
        return invalid == 0 ? 0 : 2;
    }
}
