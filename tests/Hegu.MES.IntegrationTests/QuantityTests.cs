using System.Globalization;
using Hegu.MES.Infrastructure;
using Npgsql;

namespace Hegu.MES.IntegrationTests;

public sealed partial class TransactionTests
{
    [LocalDatabaseFact]
    public async Task ReportAndRemainderSumsDoNotRoundTripThroughText()
    {
        var cs = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1", Port = TestPort, Database = "postgres", Username = "hegu",
            Password = Environment.GetEnvironmentVariable("HEGU_TEST_PG_PASSWORD")
        };
        await using var connection = new NpgsqlConnection(cs.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var db = new Db(connection);
        await db.Exec("""
            create temporary table events(batch text,lot text,source_device text,device text,action text,qty numeric(18,3));
            insert into events values ('B','L','D','D','feed',1), ('B','L','D','D','remainder',0.175),
                ('B','L','X','X','feed',1), ('B','L','D','D','correct',0.3);
            create temporary table reports(batch text,qty int,voided boolean);
            insert into reports values ('B',1,false),('B',2,true),('B',3,false);
            """);
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var comma = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            comma.NumberFormat.NumberDecimalSeparator = ",";
            CultureInfo.CurrentCulture = comma;
            var stock = new StockRepository(db);
            Assert.Equal(1.125m, await stock.UsedAmount("B", "L", "D"));
            Assert.Equal(0m, await stock.UsedAmount("B", "L", "Y"));
            Assert.Equal(4m, await new ProductionRepository(db).CountReported("B"));
        }
        finally { CultureInfo.CurrentCulture = previous; }
        await transaction.RollbackAsync();
    }
}
