namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;

sealed partial class StockRepository
{
    public async Task<MeasureBasis> Basis(string batch,string lot,string device)
    {
        var args=new {batch,lot,device};
        // Finish waiting for a concurrent policy publication before selecting the latest revision.
        if(!await db.Exists("""
            select 1 from allocations a join lots l on a.lot=l.code join materials m on l.material=m.code
            where a.batch=@batch and a.lot=@lot and a.device=@device for share of m
            """,args))throw new Rule("请核对当前批次、设备和已领用的物料批号");
        var row=await db.Get("""
            select m.code,m.unit,m.kg,o.plan,b.rules->'rates'->>m.code rate,
                p.revision,p.tolerance,p.piece,p.units
            from batches b join orders o on o.code=b.wo join lots l on l.code=@lot
            join materials m on m.code=l.material
            left join lateral (select * from measure_policies where material=m.code order by revision desc limit 1) p on true
            where b.code=@batch and m.code=any(b.bom) and b.state='生产中'
            """,args);
        if(row.Num("rate")<=0)throw new Rule("本批配方未设置该物料的每箱用量，可继续普通扫码");
        return MeasureBasis.Create(row.Str("code"),row.Str("unit"),row.Num("kg"),row.Num("rate"),row.Int("plan"),
            row.Num("tolerance"),(int)row.Num("revision"),row.Str("piece"),(int)row.Num("units"));
    }

    // Latest two observations must agree. A newer fault or a binding change invalidates the old display.
    const string Scales="""
        select m.code machine,s.id,s.observed,s.grams
        from machines m join orders o on o.line=m.line join batches b on b.wo=o.code
        join io_current c on c.machine=m.code and c.point=m.point and c.protocol=m.protocol
        cross join lateral (
            select id,observed,grams,fault,revision,
                lead(grams) over w prior,lead(observed) over w earlier,lead(revision) over w binding
            from (select * from io_samples where machine=m.code order by observed desc limit 2) pair
            window w as (order by observed desc) order by observed desc limit 1
        ) s
        where b.code=@batch and m.enabled and c.enabled and c.revision=s.revision and c.revision=s.binding
          and s.fault is null and s.grams>0 and s.grams=s.prior
          and s.observed<=clock_timestamp() and s.earlier>=clock_timestamp()-least(30,c.timeout_seconds)*interval '1 second'
          and not exists(select 1 from machine_stops t where t.machine=m.code and t.ended is null)
          and not exists(select 1 from weighings w where w.machine=m.code and w.sample=s.id)
        """;

    public async Task<JsonNode> AvailableScales(string batch) =>
        JsonNode.Parse(await db.Scalar("select coalesce(json_agg(x),'[]') from ("+Scales+" order by m.code limit 100) x",new {batch}))!;

    public async Task<ScaleSample> Sample(string batch,string machine,Guid id)
    {
        var args=new {batch,machine,id};
        await db.Exec("select 1 from machines where code=@machine for share",args);
        var row=await db.One(Scales+" and m.code=@machine and s.id=@id",args)
            ?? throw new Rule("电子秤采样已变化、已用、过期或不稳定，请刷新读数",409);
        return new(machine,id,DateTimeOffset.Parse(row.Str("observed")),row.Num("grams"));
    }

    public async Task RecordMeasure(string operation,string material,MeasureResult result,ScaleSample? sample)
    {
        if(await db.Exec("""
            insert into weighings(operation,material,machine,sample,observed,evidence)
            values(@operation,@material,@machine,@id,@observed,@data::jsonb) on conflict do nothing
            """,new {operation,material,machine=sample?.Machine,id=sample?.Id,observed=sample?.Observed.ToUniversalTime(),
                data=JsonSerializer.Serialize(result,JsonSerializerOptions.Web)})!=1)
            throw new Rule("该采样已使用，请重新称量",409);
    }
}
