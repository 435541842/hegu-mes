namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;
using Npgsql;

static class EnergyQuery
{
    static readonly JsonSerializerOptions Wire=JsonSerializerOptions.Web;
    internal sealed record Preview(object[] Rows,object[] Details,SortedDictionary<string,decimal> Fees,bool Ready)
    {
        public string Fingerprint=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(Details,Wire)));
        public string Snapshot=>JsonSerializer.Serialize(new{fees=Fees,details=Details,fingerprint=Fingerprint},Wire);
    }

    static DateTime Utc(DateOnly date)=>DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue).AddHours(-8),DateTimeKind.Utc);

    internal static async Task<Preview> Calculate(NpgsqlConnection conn,DateOnly period,bool post,CancellationToken ct)
    {
        var db=new Db(conn, ct);
        var config=await db.Get("""
            select coalesce((select json_agg(m order by meter collate "C") from (
                select meter,kind,workshop,line,machine,billing,point,high,night,gap,revision,digest is not null connected,
                to_char(starts,'YYYY-MM') start,to_char(ends,'YYYY-MM') "end",starts<@period prior
                from meter_current where starts<=@period and (ends is null or ends>=@period) and (not @post or billing)
            ) m),'[]') meters,
            coalesce((select json_agg(t) from (
              select distinct on(kind,period) kind,normal,peak,valley,hours,revision,period<@period prior
              from energy_rates where period between (@period::date-interval '1 month') and @period
              order by kind,period,revision desc) t),'[]') rates
            """,new{period,post});
        var meters=config["meters"]!.AsArray().Select(m=>m!.AsObject()).ToArray();
        var rates=config["rates"]!.AsArray().Select(r=>r!.AsObject()).ToDictionary(r=>(r.Str("kind"),r.Flag("prior")),r=>r.Deserialize<EnergyTariff>(Wire)!);
        var details=new List<object>();
        var rows=new List<object>();
        var fees=new SortedDictionary<string,decimal>(StringComparer.Ordinal);
        
        var previous=period.AddMonths(-1);
        var cycles=meters.ToDictionary(m=>m.Str("meter"),m=>{
            EnergyCycle Cycle(bool prior)=>new(prior?previous:period,rates.GetValueOrDefault((m.Str("kind"),prior)),
                m.Int("gap"),m.Num("high"),m.Num("night"));
            return (Current:Cycle(false),Previous:Cycle(true));
        });
        var latest=new Dictionary<string,object>();
        // Only the latest correction at each instant participates. Stream rows, retaining at most two months of daily bins.
        if(meters.Length>0)
        {
            await using var cmd=new NpgsqlCommand("""
                select distinct on(meter,observed) meter,observed,value,fault from energy_samples
                 where meter=any(@meters) and observed between @lo and @hi order by meter,observed,version desc
                """,conn);
            cmd.Parameters.AddWithValue("meters",cycles.Keys.ToArray());
            cmd.Parameters.AddWithValue("lo",Utc(post?period:previous).AddDays(-2));
            cmd.Parameters.AddWithValue("hi",Utc(period.AddMonths(1)).AddDays(2));
            await using var reader=await cmd.ExecuteReaderAsync(ct);
            string? last=null;
            DateTime at=default;
            decimal? value=null;
            var upper=period.AddMonths(1).ToDateTime(TimeOnly.MinValue);
            while(await reader.ReadAsync(ct))
            {
                var code=reader.GetString(0);
                var (now,old)=cycles[code];
                var stamp=reader.GetDateTime(1);
                var local=stamp.AddHours(8);
                if(last!=code){value=null;last=code;}
                if(reader.IsDBNull(2)){now.Fault(local);continue;}
                var n=reader.GetDecimal(2);
                if(value!=null)
                {
                    now.Add(at,value.Value,local,n);
                    if(!post)old.Add(at,value.Value,local,n);
                }
                at=local;value=n;
                if(!post && local<=upper)latest[code]=new{stamp,value=n};
            }
        }
        // An explicit empty replacement can clear an earlier link after retirement of the last billing meter.
        var ready=meters.Any(m=>m.Flag("billing")) ||
            await db.Exists("select 1 from current_pools where period=@period and energy is not null",new{period});
        foreach(var m in meters)
        {
            var meter=m.Str("meter");
            var kind=m.Str("kind");
            var (current,prior)=cycles[meter];
            var tariff=rates.GetValueOrDefault((kind,false));
            if(m.Flag("billing"))
            {
                ready &= current.Ready;
                fees[kind]=fees.GetValueOrDefault(kind)+(current.Fee??0);
                details.Add(new{meter,kind,tariff,current.Usage,current.Fee,peak=decimal.Round(current.Peak,6),
                    valley=decimal.Round(current.Valley,6),normal=decimal.Round(current.Normal,6),
                    daily=current.Days.Select(d=>decimal.Round(d.Usage,6))});
            }
            if(!post)rows.Add(new{config=m,current,previous=m.Flag("prior") && prior.Full?(decimal?)prior.Usage:null,
                last=latest.GetValueOrDefault(meter)});
        }
        return new(rows.ToArray(),details.ToArray(),fees,ready && fees.Values.All(x=>x<=100000000));
    }

    public static async Task<object> Read(NpgsqlDataSource source,Staff staff,string? month,string? meter,int page,CancellationToken ct)
    {
        if(page is <0 or >1000000 || meter?.Length>48)throw new Rule("请检查表号与页码");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        if(staff.Role=="custom")
        {
            if(!(await ScopedAccess.Load(db,staff)).Roles.Any(r=>r.Menus.Contains("energy")))throw AccessProfile.Denied();
        }
        else if(staff.Role is not ("admin" or "leader" or "viewer"))throw AccessProfile.Denied();
        var today=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));
        var period=CostPeriod.Month(month??today.ToString("yyyy-MM"),today,false);
        var preview=await Calculate(conn,period,false,ct);
        var state=await db.Get("""
            select coalesce((select json_agg(t) from (select distinct on(kind) kind,hours,normal,peak,valley,revision,actor
              from energy_rates where period=@period order by kind,revision desc) t),'[]') rates,
            coalesce((select json_agg(x) from (
              select o.line,o.product,p.name,r.occurred_at<@lo prior,sum(r.qty) qty
              from reports r join batches b on b.code=r.batch join orders o on o.code=b.wo join products p on p.code=o.product
              where r.confirmed and not r.voided and b.rules->>'wipMaterial' is null and r.occurred_at>=@prior and r.occurred_at<@hi
              group by o.line,o.product,p.name,r.occurred_at<@lo order by o.line,o.product) x),'[]') outputs,
            (select json_agg(x order by id) from (select id,name from lines)x) lines,
            coalesce((select json_agg(x order by code) from (select code,line,name from machines where enabled)x),'[]') machines,
            coalesce((select json_agg(x) from (select id,observed,value,fault,version,actor,note,created from energy_samples
             where meter=@meter and observed between @lo and @hi order by observed desc,version desc limit 41 offset @skip)x),'[]') samples,
            exists(select 1 from cost_periods where period=@period and kind='结转') locked,
            coalesce((select revision from current_pools where period=@period),0) revision,
            (select energy->>'fingerprint' from current_pools where period=@period) linked,
            (select energy->'fees' from current_pools where period=@period) booked
            """,new{period,lo=Utc(period),hi=Utc(period.AddMonths(1)),prior=Utc(period.AddMonths(-1)),meter=meter??"",skip=page*40});
        var complete=period.AddMonths(1)<=today;
        return new{state,month=period.ToString("yyyy-MM"),today=today.ToString("yyyy-MM"),complete,preview.Rows,
            preview.Fingerprint,preview.Fees,ready=complete && preview.Ready && !state.Flag("locked") && state.Str("linked")!=preview.Fingerprint};
    }
}
