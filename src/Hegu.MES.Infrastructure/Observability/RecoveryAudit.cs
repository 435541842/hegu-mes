namespace Hegu.MES.Infrastructure;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Npgsql;
using System.Security.Cryptography;

// Runs before migrations and hosted services. Never start a Worker on the restored database.
internal static class RecoveryAudit
{
    internal static async Task Run(NpgsqlDataSource source, IDataProtectionProvider protection, IKeyManager ring)
    {
        var keys = ring.GetAllKeys().Where(k => !k.IsRevoked).ToList();
        if (keys.Count == 0 || keys.Any(k => k.CreateEncryptor() == null))
            throw new InvalidOperationException("无法读取全部有效恢复密钥");
        await using var conn = await source.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        var db = new Db(conn);
        await db.Exec("set transaction read only");
        if (await db.Exists("""
            select 1 where exists(select from access_sessions where ended is null)
                or exists(select from identity_tickets)
                or exists(select from grants where active and not blocked)
                or exists(select from identity_factors where pending_key is not null)
            """)) throw new InvalidOperationException("请先执行恢复隔离与核账");
        int factors=0, files=0;
        var protector=protection.CreateProtector("hegu-mes.totp.v1");
        await using (var cmd = new NpgsqlCommand("select login,protected_key from identity_factors where protected_key is not null",conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while(await reader.ReadAsync())
            {
                var raw=protector.CreateProtector(reader.GetString(0)).Unprotect(Convert.FromBase64String(reader.GetString(1)));
                try
                {
                    if(raw.Length!=20) throw new InvalidOperationException("恢复验证器长度不符");
                    factors++;
                }
                finally { CryptographicOperations.ZeroMemory(raw); }
            }
        }
        await using (var cmd = new NpgsqlCommand("""
             select source,digest from transfers where not expired and source is not null
             union all select artifact,null from transfers where not expired and artifact is not null
             """,conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while(await reader.ReadAsync())
            {
                var path=TransferStorage.FilePath(reader.GetString(0));
                await using var input=File.OpenRead(path);
                if (input.Length==0 || (!reader.IsDBNull(1) &&
                    !string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(input)),reader.GetString(1),StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("恢复任务附件不匹配");
                files++;
            }
        }
        Console.WriteLine($"恢复密钥 {keys.Count} · 验证器 {factors} · 附件 {files}");
    }
}
