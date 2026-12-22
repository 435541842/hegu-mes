using Hegu.MES.Infrastructure;
using Hegu.MES.SharedKernel;
using Npgsql;

namespace Hegu.MES.IntegrationTests;

public sealed partial class TransactionTests
{
    static async Task<NpgsqlConnection> Local()
    {
        var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder {
            Host="127.0.0.1",Port=TestPort,Database="postgres",Username="hegu",
            Password=Environment.GetEnvironmentVariable("HEGU_TEST_PG_PASSWORD"),Timezone="Asia/Shanghai",
            Pooling=false
        }.ConnectionString);
        await conn.OpenAsync();
        return conn;
    }

    [LocalDatabaseFact]
    public async Task InterruptedReadReleasesConnectionAndRollsBack()
    {
        await using var conn=await Local();
        var db=new Db(conn);
        await db.Exec("create temporary table cancelled_work(n int)");
        await using (var tx=await conn.BeginTransactionAsync())
        {
            await db.Exec("insert into cancelled_work values (1)");
            using var cancel=new CancellationTokenSource(TimeSpan.FromMilliseconds(180));
            var query=new Db(conn,cancel.Token);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>query.Scalar("select pg_sleep(10)"));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>query.Exec("insert into cancelled_work values(2)"));
        }
        Assert.Equal("0",await db.Scalar("select count(*) from cancelled_work"));
    }

    [Theory]
    [InlineData(12)]
    [InlineData(24)]
    [InlineData(48)]
    public async Task SharedStorageHasOneOwnerEvenDuringConcurrentStartup(int contenders)
    {
        var root=Directory.CreateTempSubdirectory("hegu61-");
        try
        {
            var a=new TransferBoundary("mes","plant_a","WEST",Guid.NewGuid());
            var b=a with {Site="EAST",Epoch=Guid.NewGuid()};
            var results=await Task.WhenAll(Enumerable.Range(0,contenders).Select(n=>Task.Run(async ()=>
            {
                var owner=n%2==0?a:b;
                try { await owner.Bind(root.FullName);return owner; }
                catch(Rule e) when(e.Status==503){return null;}
            })));
            var winner=Assert.Single(results.Where(r=>r!=null).Distinct());
            Assert.Equal(contenders/2,results.Count(r=>r!=null));
            await winner!.Bind(root.FullName);
            await Assert.ThrowsAsync<Rule>(()=>(winner with {Epoch=Guid.NewGuid()}).Bind(root.FullName));
            Assert.Single(root.GetFiles());
        }
        finally { root.Delete(true); }
    }

    [LocalDatabaseFact]
    public async Task ExportScopeMustMatchFactoryEpochAndAttempt()
    {
        await using var conn=await Local();
        await using var tx=await conn.BeginTransactionAsync();
        var db=new Db(conn);
        var space="trial_"+Guid.NewGuid().ToString("N");
        await db.Exec($"create schema {space}; set local search_path={space}");
        await SchemaMigration.Upgrade(db);
        var identity=await TransferBoundary.Read(db);
        var id=Guid.NewGuid();
        await db.Exec("""
            insert into transfers(id,actor,role_key,actor_version,full_name,kind,format,stage,status,attempt)
            values(@id,'admin','admin','demo','演练','操作流水','csv','导出','处理中',2)
            """,new{id});
        await db.Exec("set local search_path=public");
        await identity.VerifySnapshot(db,id,2);
        Assert.Equal(space,await db.Scalar("select current_schema()"));
        await Assert.ThrowsAsync<Rule>(()=>identity.VerifySnapshot(db,id,1));
        await Assert.ThrowsAsync<Rule>(()=>identity.VerifySnapshot(db,Guid.NewGuid(),2));
        foreach (var other in new[]{identity with {Database="wrong"},identity with {Schema="missing"},
            identity with {Site="WEST"},identity with {Epoch=Guid.NewGuid()}})
            await Assert.ThrowsAsync<Rule>(()=>other.VerifySnapshot(db,id,2));
        await db.Exec("update transfers set status='已取消'");
        await Assert.ThrowsAsync<Rule>(()=>identity.VerifySnapshot(db,id,2));
    }
}
