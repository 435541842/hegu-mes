namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text;
using System.Security.Cryptography;

static class Telemetry
{
    public static async Task<object> Accept(NpgsqlDataSource source,ReadingBatch batch,string credential,CancellationToken ct)
    {
        static Rule Denied()=>new("采集凭据或设备绑定无效",403);
        if(credential.Length!=71 || !credential.StartsWith("Bearer ",StringComparison.Ordinal)
           || string.IsNullOrWhiteSpace(batch.Machine) || batch.Machine.Length>48)throw Denied();
        if(batch.Samples is not {Length: >0 and <=100})throw new Rule("每次提交 1 至 100 个样本");
        var digest=SHA256.HashData(Encoding.UTF8.GetBytes(credential[7..]));
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn);
        var machine=batch.Machine;
        // Share the same per-device lock with binding changes and OEE confirmation.
        if(!await db.Exists("select 1 from machines where code=@machine and enabled for update",new{machine}))throw Denied();
        var current=await db.One("""
            select c.revision,c.digest from io_current c join machines m on m.code=c.machine
            where c.machine=@machine and c.enabled and c.protocol=m.protocol and c.point=m.point
             and c.protocol=@protocol and c.point=@point
            """,new{machine,batch.Protocol,batch.Point});
        if(current==null || !CryptographicOperations.FixedTimeEquals(digest,Convert.FromHexString(current.Str("digest"))))throw Denied();
        var now=DateTimeOffset.UtcNow;
        var ids=new HashSet<Guid>();
        foreach(var r in batch.Samples)
        {
            if(r==null||r.Id==Guid.Empty||!ids.Add(r.Id))throw new Rule("采样标识为空或批内重复");
            SignalPolicy.Validate(r.Observed,now,r.Total,r.Rejects,r.Running,r.Grams,r.Fault);
        }
        var input=new{machine,revision=current.Int("revision"),payload=JsonSerializer.Serialize(batch.Samples,JsonSerializerOptions.Web)};
        const string rows="""
            with incoming as (select * from jsonb_to_recordset(@payload::jsonb)
              as r(id uuid,observed timestamptz,total bigint,rejects bigint,running boolean,grams numeric,fault text))

            """;
        var inserted=await db.Exec(rows+"""
            insert into io_samples(machine,revision,id,observed,total,rejects,running,grams,fault)
             select @machine,@revision,id,observed,total,rejects,running,grams,fault from incoming
             on conflict do nothing
            """,input);
        if(inserted!=batch.Samples.Length && await db.Exists(rows+"""
            select 1 from incoming i left join io_samples s on s.machine=@machine and s.id=i.id
            where s.id is null or (s.observed,s.total,s.rejects,s.running,s.grams,s.fault) is distinct from
              (i.observed,i.total,i.rejects,i.running,i.grams,i.fault)
            """,input))throw new Rule("同一设备的采样编号或时间发生冲突，整批未接收",409);
        await tx.CommitAsync(ct);
        return new{accepted=batch.Samples.Length,inserted};
    }
}
