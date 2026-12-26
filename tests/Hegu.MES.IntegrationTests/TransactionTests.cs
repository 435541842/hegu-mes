using Hegu.MES.Domain;
using Hegu.MES.Infrastructure;
using Npgsql;

namespace Hegu.MES.IntegrationTests;

public sealed partial class TransactionTests
{
    static int TestPort => int.Parse(Environment.GetEnvironmentVariable("HEGU_TEST_PORT") ?? "55437");

    sealed class LocalDatabaseFact : FactAttribute
    {
        public LocalDatabaseFact()
        {
            if (Environment.GetEnvironmentVariable("HEGU_TEST_PG") != "1")
                Skip = "Run bash scripts/test-dotnet.sh to use the isolated local database.";
        }
    }

    [LocalDatabaseFact]
    public async Task IntermediateLifetimeStartsAtProductionAndExpiresBeforeIssue()
    {
        var cs = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = TestPort,
            Database = "postgres",
            Username = "hegu",
            Password = Environment.GetEnvironmentVariable("HEGU_TEST_PG_PASSWORD"),
            Timezone = "Asia/Shanghai"
        };
        await using var conn = new NpgsqlConnection(cs.ConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var db = new Db(conn);
        var schema = "transaction_" + Guid.NewGuid().ToString("N");
        await db.Exec($"create schema {schema}; set local search_path={schema}");
        await SchemaMigration.Upgrade(db);
        await Seed.Load(db);
        var repo = new IntermediateStock(db);
        var stock = new StockRepository(db);
        await db.Exec("""
            insert into materials(code,name,kind,days,unit,kg) values('W','测试半成品','半成品',2,'袋',1);
            update batches set started=current_date-3,state='已结批' where code='B-1';
            insert into events(id,action,batch,lot,qty,actor,device)
            values('stage','stageWip','B-1','WIP-1',4,'warehouse','D01');
            """);
        async Task Stage() => await repo.Stage("stage","B-1","WIP-1","W",4,"冷库");
        await Assert.ThrowsAsync<Hegu.MES.SharedKernel.Rule>(Stage);
        Assert.False(await db.Exists("select 1 from lots where code='WIP-1'"));
        await db.Exec("update batches set started=current_date-1 where code='B-1'");
        await Stage();
        Assert.True(await db.Exists("select 1 from lots where code='WIP-1' and made=current_date-1 and expires=current_date+1 and frozen"));
        await db.Exec("update lots set made=current_date-3,expires=current_date-1,frozen=false where code='WIP-1'");
        var expired = await stock.LockLot("WIP-1",false);
        Assert.Throws<Hegu.MES.SharedKernel.Rule>(()=>expired.EnsureUsable(["W"]));
        Assert.True((await new Inventory(db).ReadBalance("WIP-1")).Item2);
        Assert.Equal("", await db.Scalar("select first_stock('W','FEFO')"));
        await tx.RollbackAsync();
    }

    [LocalDatabaseFact]
    public async Task OppositeBatchAndDeviceDiscrepanciesCannotCancelOut()
    {
        var cs = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = TestPort,
            Database = "postgres",
            Username = "hegu",
            Password = Environment.GetEnvironmentVariable("HEGU_TEST_PG_PASSWORD"),
            Timezone = "Asia/Shanghai"
        };
        await using var conn = new NpgsqlConnection(cs.ConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var db = new Db(conn);
        var schema = "transaction_" + Guid.NewGuid().ToString("N");
        await db.Exec($"create schema {schema}; set local search_path={schema}");
        await SchemaMigration.Upgrade(db);
        await Seed.Load(db);
        var dispatch = new DispatchRepository(db);
        async Task<LotBalance> Read() => (await dispatch.InputBalances("B-1")).Single(x => x.Lot == "L-RM01");
        var normal = await Read();
        normal.EnsureCleared();
        await db.Exec("""
            update allocations set qty=qty+case batch when 'B-1' then 1 else -1 end
            where lot='L-RM01' and batch in ('B-1','B-2');
            update allocations set reserved=1 where batch='B-1' and lot='L-RM01';
            insert into grants(id,allocation,qty,expires)
                select 'swapped',id,1,now()+interval '5 minutes' from allocations where batch='B-2' and lot='L-RM01';
            """);
        var shifted = await Read();
        Assert.Equal(0, shifted.Difference);
        Assert.Equal(2, shifted.LineGap);
        Assert.Equal(2, shifted.GrantGap);
        Assert.Throws<Hegu.MES.SharedKernel.Rule>(shifted.EnsureCleared);
        await tx.RollbackAsync();
    }

    [LocalDatabaseFact]
    public async Task MigrationsFailClosedAndRemainAtomic()
    {
        var cs = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = TestPort,
            Database = "postgres",
            Username = "hegu",
            Password = Environment.GetEnvironmentVariable("HEGU_TEST_PG_PASSWORD"),
            Timezone = "Asia/Shanghai"
        };
        await using var conn = new NpgsqlConnection(cs.ConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var db = new Db(conn);
        var schema = "transaction_" + Guid.NewGuid().ToString("N");
        await db.Exec($"create schema {schema}; set local search_path={schema}");
        await using var stream = typeof(Db).Assembly.GetManifestResourceStream("Hegu.MES.Infrastructure.schema.sql")!;
        await db.Exec(await new StreamReader(stream).ReadToEndAsync());
        await db.Exec("insert into lines(id,name) values(71,'legacy')");
        await tx.SaveAsync("baseline");
        await db.Exec("create table transfers_artifact_file(id int)");
        await Assert.ThrowsAsync<PostgresException>(() => SchemaMigration.Upgrade(db));
        await tx.RollbackAsync("baseline");
        Assert.False(await db.Exists("select to_regclass('schema_migrations')::text"));
        Assert.False(await db.Exists("select to_regclass('transfers_source_file')::text"));
        await SchemaMigration.Upgrade(db);
        var history = await db.Scalar("select json_agg(m order by version) from schema_migrations m");
        await SchemaMigration.Upgrade(db);
        Assert.Equal(history, await db.Scalar("select json_agg(m order by version) from schema_migrations m"));
        Assert.Equal("legacy", await db.Scalar("select name from lines where id=71"));
        Assert.Equal("61", await db.Scalar("select count(*) from schema_migrations"));
        foreach (var sabotage in new[] {
            "update schema_migrations set checksum='changed' where version=1",
            "delete from schema_migrations where version=1",
            "insert into schema_migrations(version,title,checksum,duration_ms) select max(version)+1,'future','unknown',0 from schema_migrations" })
        {
            await tx.SaveAsync("verified");
            await db.Exec(sabotage);
            await Assert.ThrowsAsync<InvalidOperationException>(() => SchemaMigration.Upgrade(db));
            await tx.RollbackAsync("verified");
        }
        await tx.RollbackAsync();
    }

    [LocalDatabaseFact]
    public async Task LegacyEvidenceIsReadWithoutRewritingAndInvalidPhotosCannotPass()
    {
        var cs = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1", Port = TestPort, Database = "postgres", Username = "hegu",
            Password = Environment.GetEnvironmentVariable("HEGU_TEST_PG_PASSWORD")
        };
        await using var conn = new NpgsqlConnection(cs.ConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var db = new Db(conn);
        var schema = "transaction_" + Guid.NewGuid().ToString("N");
        await db.Exec($"create schema {schema}; set local search_path={schema}");
        await using var stream = typeof(Db).Assembly.GetManifestResourceStream("Hegu.MES.Infrastructure.schema.sql")!;
        await db.Exec(await new StreamReader(stream).ReadToEndAsync());
        await db.Exec("""
            insert into lines(id,name) values(77,'TEST');
            insert into products(code,name,bom) values('P','demo',array['M']);
            insert into orders(code,line,product,plan) values('O',77,'P',20);
            insert into batches(code,wo,version,bom,rules,config,qty,labeled,state)
            values('B','O',1,array['M'],'{}','{}',20,20,'待放行');
            insert into events(id,action,actor,device,batch) values
            ('a','inspect','qc','D01','B'),('b','inspect','qc','D01','B');
            insert into inspections(id,batch,kind,passed,note,photo) values
            ('a','B','清场',true,'OK',@file), ('b','B','首袋喷码',true,'OK',decode('ffd8ff'||repeat('00',164)||'ffd9','hex'));
            """, new { file = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"fixtures","inspection.jpg")) });
        await SchemaMigration.Upgrade(db);
        var quality = new Quality(db, "B");
        await quality.CheckStep("feed");
        foreach (var action in new[] { "pack", "label", "release", "ship" })
        {
            var error = await Assert.ThrowsAsync<Hegu.MES.SharedKernel.Rule>(() => quality.CheckStep(action));
            Assert.Contains("历史首袋喷码",error.Message);
        }
        Assert.Equal("169",await db.Scalar("select octet_length(photo) from inspections where id='b'"));
        Assert.False(await db.Exists("select 1 from inspections where details ? 'photoEvidence'"));
        await tx.RollbackAsync();
    }

    [LocalDatabaseFact]
    public async Task ReleaseAndOutboxRollbackTogether()
    {
        var cs = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = TestPort,
            Database = "postgres",
            Username = "hegu",
            Password = Environment.GetEnvironmentVariable("HEGU_TEST_PG_PASSWORD"),
            Timezone = "Asia/Shanghai"
        };
        await using var conn = new NpgsqlConnection(cs.ConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var db = new Db(conn);
        var schema = "transaction_" + Guid.NewGuid().ToString("N");
        await db.Exec($"create schema {schema}; set local search_path={schema}");
        await using var stream = typeof(Db).Assembly.GetManifestResourceStream("Hegu.MES.Infrastructure.schema.sql")!;
        await db.Exec(await new StreamReader(stream).ReadToEndAsync());
        await db.Exec("""
            insert into lines(id,name) values(77,'TEST');
            insert into products(code,name,bom) values('P','demo',array['M']);
            insert into orders(code,line,product,plan) values('O',77,'P',20);
            insert into batches(code,wo,version,bom,rules,config,qty,labeled,state)
            values('B','O',1,array['M'],'{}','{}',20,20,'待放行');
            """);
        var dispatch = new DispatchRepository(db);
        await tx.SaveAsync("before_release");
        await dispatch.Release("B", 1);
        await dispatch.Enqueue("test_release", new BatchReleased("B", 20, 1));
        await tx.RollbackAsync("before_release");
        Assert.Equal("待放行", await db.Scalar("select state from batches where code='B'"));
        Assert.False(await db.Exists("select 1 from domain_outbox"));

        await dispatch.Release("B", 1);
        await dispatch.Enqueue("test_release", new BatchReleased("B", 20, 1));
        await db.Exec("insert into events(id,action,actor,device) values('test_release','release','qc','D')");
        await db.Exec("set constraints all immediate");
        await tx.SaveAsync("before_publish");
        await Outbox.Publish(db);
        Assert.True(await db.Exists("select 1 from domain_outbox where published is not null"));
        await tx.RollbackAsync("before_publish");
        Assert.True(await db.Exists("select 1 from domain_outbox where published is null"));
        await Outbox.Publish(db);
        var timestamp = await db.Scalar("select published::text from domain_outbox");
        Assert.NotEmpty(timestamp);
        await Outbox.Publish(db);
        Assert.Equal(timestamp, await db.Scalar("select published::text from domain_outbox"));
        await tx.RollbackAsync();
    }
}
