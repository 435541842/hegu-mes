namespace Hegu.MES.Infrastructure;

using Npgsql;

// Resolve the identity from the actual primary session, never from an export request.
sealed record TransferBoundary(string Database,string Schema,string Site,Guid Epoch)
{
    public static async Task<TransferBoundary> Read(Db db)
    {
        var row=await db.Get("""
            select current_database() db,current_schema() space,site,epoch,
                   (select count(*)=@latest and max(version)=@latest from schema_migrations) compatible
              from group_identity cross join sync_version
            """,new {latest=SchemaMigration.Latest});
        if(!row.Flag("compatible"))throw new Rule("任务库迁移版本不符，请核对 API 和 Worker 版本",503);
        return new(row.Need("db"),row.Need("space"),row.Need("site"),Guid.Parse(row.Need("epoch")));
    }

    public static async Task CheckRoot(NpgsqlDataSource source,string? configured,string? root)
    {
        await using var conn=await source.OpenConnectionAsync();
        var identity=await Read(new Db(conn));
        if(identity.Site!=(string.IsNullOrEmpty(configured)?"MAIN":configured))
            throw new Rule("任务服务和工厂身份不一致",503);
        if(!string.IsNullOrEmpty(root))await identity.Bind(root);
    }

    static readonly SemaphoreSlim LocalClaim = new(1,1);
    internal async Task Bind(string root,CancellationToken ct=default)
    {
        await LocalClaim.WaitAsync(ct);
        try { await BindDirectory(root,ct); }
        finally { LocalClaim.Release(); }
    }

    // Never rename over the owner. CreateNew requests exclusive creation from the filesystem.
    async Task BindDirectory(string root,CancellationToken ct)
    {
        if(!Path.IsPathFullyQualified(root))throw new Rule("任务目录须使用绝对路径",503);
        Directory.CreateDirectory(root);
        var path=Path.Combine(root,".hegu-transfer-owner");
        var owner=Site+"|"+Epoch.ToString("N");
        if(!File.Exists(path))
        {
            FileStream? claim=null;
            try { claim=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.ReadWrite); }
            catch(IOException) when(File.Exists(path)) { }
            if(claim!=null)
            {
                using(claim)
                {
                    claim.Write(System.Text.Encoding.UTF8.GetBytes(owner));
                    claim.Flush(true);
                }
            }
        }
        // Other processes may observe the directory entry before its contents are flushed.
        for(int attempt=0;attempt<30;attempt++)
        {
            try
            {
                await using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
                using var reader=new StreamReader(file);
                var found=await reader.ReadToEndAsync(ct);
                if(found==owner)return;
                if(found.Length!=0 && !owner.StartsWith(found,StringComparison.Ordinal))break;
            }
            catch(IOException) when(attempt<29) { }
            await Task.Delay(40,ct);
        }
        throw new Rule("任务目录归属不匹配或标记不完整，请核对共享存储配置",503);
    }

    // This runs on the very same read-only transaction used for count and streaming.
    internal async Task VerifySnapshot(Db reader,Guid id,int attempt)
    {
        await reader.Exec("select set_config('search_path',quote_ident(@space),true)",new{space=Schema});
        if(!await reader.Exists("select 1 where current_schema()::text=@space and current_database()::text=@db",
            new{space=Schema,db=Database}) || await Read(reader)!=this ||
            !await reader.Exists("select 1 from transfers where id=@id and attempt=@attempt and status='处理中'",new{id,attempt}))
            throw new Rule("只读备库与任务所属工厂或执行批次不一致，已停止导出",409);
    }
}
