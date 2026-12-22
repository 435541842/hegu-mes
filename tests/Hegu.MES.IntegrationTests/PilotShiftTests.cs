using Hegu.MES.Infrastructure;
using Hegu.MES.Contracts;

namespace Hegu.MES.IntegrationTests;

public sealed partial class TransactionTests
{
    [LocalDatabaseFact]
    public async Task OnlyWholeShiftsCountAndLateReportsInvalidateEvidence()
    {
        await using var conn=await Local();
        await using var tx=await conn.BeginTransactionAsync();
        var db=new Db(conn);
        var schema="shift_"+Guid.NewGuid().ToString("N");
        await db.Exec($"create schema {schema}; set local search_path={schema}");
        await SchemaMigration.Upgrade(db);
        await Seed.Load(db);
        await db.Exec("""
            create temp table closed_period on commit drop as
            with clock as (select production_date(now()) d)
            select d-1 as day,'夜班' as shift,shift_at(d-1,true) as starts,shift_at(d,false) as ends
              from clock where now()<shift_at(d,true)
            union all
            select d,'白班',shift_at(d,false),shift_at(d,true) from clock where now()>=shift_at(d,true);
            insert into launch_history(operation,release,rehearsal,item,decision,actor,evidence,previous,snapshot,created)
            select gen_random_uuid(),'lab',true,'单线试点','签核','other','演练记录',0,'{}',starts from closed_period;
            insert into batches(code,wo,version,bom,rules,config,state,released,qty,started)
            select 'S72',o.code,1,p.bom,p.rules,'{}','已放行',now(),8,c.starts
            from orders o join products p on p.code=o.product cross join closed_period c where o.line=9;
            insert into events(id,action,batch,actor,device,qty,at)
            select 's72-feed','feed','S72','operator','D01',1,starts from closed_period
            union all select 's72-report','report','S72','operator','D01',8,ends-interval '1 second' from closed_period
            union all select 's72-next','feed','S72','operator','D01',1,ends from closed_period;
            insert into reports(id,batch,qty,confirmed,device,occurred_at)
            select 's72-report','S72',8,true,'D01',ends-interval '1 second' from closed_period;
            """);
        var pilot=(long)await db.Quantity("select max(seq) from launch_history",new {});
        var before=await PilotShifts.Read(db,9,pilot);
        Assert.False(before.Flag("eligible"));
        Assert.Single(before["shifts"]!.AsArray());
        Assert.Equal(1,before["shifts"]![0]!.AsObject().Int("feeds"));
        await db.Exec("""
            insert into shift_handoffs(day,shift,line,submitted_by,submitted_name,summary,snapshot,
                accepted_by,accepted_name,accepted_at,receipt)
            select day,shift,9,'out','交班','交接记录','{"confirmed":8,"pending":0,"grants":0}',
              'in','接班',now(),'核对完成' from closed_period
            """);
        var complete=await PilotShifts.Read(db,9,pilot);
        Assert.True(complete.Flag("eligible"),complete.ToJsonString());
        Assert.Equal(complete.Str("token"),(await PilotShifts.Read(db,9,pilot)).Str("token"));
        Assert.False((await PilotShifts.Read(db,2,pilot)).Flag("eligible"));
        await db.Exec("update reports set qty=9 where id='s72-report'");
        var changed=await PilotShifts.Read(db,9,pilot);
        Assert.False(changed.Flag("eligible"));
        Assert.NotEqual(complete.Str("token"),changed.Str("token"));
        await tx.RollbackAsync();
    }
}
