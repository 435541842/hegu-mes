namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

sealed class Energy(Db db):IEnergy
{
    public async Task Configure(MeterRequest m,DateOnly start,DateOnly? end,string actor)
    {
        await Finance.BookLock(db);
        if(m.Revision>0)await Lock(m.Meter);
        var machine=string.IsNullOrWhiteSpace(m.Machine)?null:m.Machine;
        if(await db.Exec("""
            insert into energy_meters(meter,revision,kind,workshop,line,machine,starts,ends,billing,point,digest,
               high,night,gap,operation,actor,note)
            select @meter,@revision+1,@kind,@workshop,@line,@machine,@start,@end,@billing,@point,
              case when @disconnect then null else coalesce(@digest,c.digest) end,@high,@night,@gap,@id,@actor,@note
            from lines l left join meter_current c on c.meter=@meter
            where l.id=@line and (@machine::text is null or exists(select 1 from machines where code=@machine and line=@line))
              and coalesce(c.revision,0)=@revision
              and (c.meter is null or (c.kind,c.workshop,c.line,c.machine,c.starts,c.billing,c.point,c.gap)
                 is not distinct from (@kind,@workshop,@line,@machine,@start,@billing,@point,@gap))
              and not exists(select 1 from cost_periods j where j.kind='结转' and @billing
                 and j.period>=@start and ((@end::date is null or j.period<=@end)
                 <> (c.meter is not null and (c.ends is null or j.period<=c.ends))))
            """,new{m.Meter,m.Revision,m.Kind,m.Workshop,m.Line,machine,start,end,m.Billing,m.Point,m.Digest,m.Disconnect,
                high=m.Limit,m.Night,m.Gap,id=m.Id.Trim(),actor,m.Note})!=1)
            throw new Rule("表计版本、归属或账期冲突，已建表的计量范围不能修改",409);
        await db.Exec("insert into energy_generation values(@meter,0) on conflict do nothing",new{m.Meter});
    }

    public async Task Price(EnergyRateRequest r,DateOnly period,string actor)
    {
        await Finance.BookLock(db);
        if(await db.Exec("""
            insert into energy_rates(period,kind,revision,normal,peak,valley,hours,operation,actor,note)
            select @period,@kind,@revision+1,@normal,@peak,@valley,@hours,@id,@actor,@note
            where @revision=coalesce((select max(revision) from energy_rates where period=@period and kind=@kind),0)
             and not exists(select 1 from cost_periods where period=@period and kind='结转')
            """,new{period,r.Kind,r.Revision,r.Normal,r.Peak,r.Valley,r.Hours,id=r.Id.Trim(),actor,r.Note})!=1)
            throw new Rule("费率已更新或已结转",409);
    }

    static void Validate(EnergySample? s)
    {
        if(s==null || s.Id==Guid.Empty || s.Observed<DateTimeOffset.UnixEpoch || s.Observed>DateTimeOffset.UtcNow ||
            !(s.Fault==null ? s.Value is >=0 and <1000000000000000m && decimal.Round(s.Value.Value,6)==s.Value :
              s.Value==null && s.Fault is "通信失败" or "数据异常"))
            throw new Rule("请检查采样编号、时刻、累计值（非负，最多六位小数）或故障类型");
    }

    async Task Lock(string meter)
    {
        if(await db.Exec("update energy_generation set generation=generation+1 where meter=@meter",new{meter})!=1)
            throw new Rule("表计不存在",409);
    }

    public async Task Read(MeterReadingRequest s,string actor)
    {
        var sample=new EnergySample(Guid.NewGuid(),s.Observed,s.Value);
        Validate(sample);
        await Lock(s.Meter);
        if(await db.Exec("""
            insert into energy_samples(meter,revision,id,observed,value,version,operation,actor,note)
            select m.meter,m.revision,@id,@observed,@value,coalesce(s.version,0)+1,@operation,@actor,@note
            from meter_current m left join lateral (select id,version from energy_samples
              where meter=m.meter and observed=@observed order by version desc limit 1) s on true
            where m.meter=@meter and s.id is not distinct from @replace::uuid
            """,new{s.Meter,sample.Id,observed=s.Observed.UtcDateTime,s.Value,s.Replace,operation=s.Id.Trim(),actor,s.Note})!=1)
            throw new Rule("该时刻已有读数或原读数已变更，请刷新后更正",409);
    }

    public static async Task<object> Accept(NpgsqlDataSource source,EnergyBatch batch,string credential,CancellationToken ct)
    {
        static Rule Denied()=>new("表计凭据或点位不符",403);
        if(credential.Length!=71 || !credential.StartsWith("Bearer ",StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(batch.Meter) || batch.Meter.Length>48)throw Denied();
        if(batch.Samples is not {Length:>0 and <=100})throw new Rule("每次上传 1 至 100 条样本");
        var ids=new HashSet<Guid>();
        foreach(var sample in batch.Samples)
        {
            Validate(sample);
            if(!ids.Add(sample.Id))throw new Rule("批内采样编号重复");
        }
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn);
        var current=await db.One("""
            select m.digest,m.revision from meter_current m join energy_generation g using(meter)
             where m.meter=@meter and m.point=@point and m.digest is not null for update of g
            """,new{batch.Meter,batch.Point});
        if(current==null || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(current.Str("digest")),
            SHA256.HashData(Encoding.UTF8.GetBytes(credential[7..]))))throw Denied();
        // Re-read after acquiring the per-meter lock in case a key rotation committed while waiting.
        if(!await db.Exists("select 1 from meter_current where meter=@meter and revision=@revision",
            new{batch.Meter,revision=current.Int("revision")}))throw Denied();
        await new Energy(db).Lock(batch.Meter);
        var args=new{batch.Meter,revision=current.Int("revision"),payload=JsonSerializer.Serialize(batch.Samples,JsonSerializerOptions.Web)};
        const string rows="""
            with incoming as (select * from jsonb_to_recordset(@payload::jsonb)
              as r(id uuid,observed timestamptz,value numeric,fault text))

            """;
        var inserted=await db.Exec(rows+"""
            insert into energy_samples(meter,revision,id,observed,value,fault)
            select @meter,@revision,id,observed,value,fault from incoming on conflict do nothing
            """,args);
        if(inserted!=batch.Samples.Length && await db.Exists(rows+"""
            select 1 from incoming i left join energy_samples s on s.meter=@meter and s.id=i.id
            where s.id is null or (s.observed,s.value,s.fault) is distinct from (i.observed,i.value,i.fault)
            """,args))throw new Rule("采样编号或时刻冲突，整批回滚",409);
        await tx.CommitAsync(ct);
        return new{accepted=batch.Samples.Length,inserted};
    }
}
