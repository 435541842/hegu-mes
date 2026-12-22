namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task Energy(IOperationRequest? input)
    {
        Require(batch=="" && wo=="" && lot=="" && qty==0 && p.Need("note").Length<=200,"请核对表计操作，说明最多 200 字");
        var today=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));
        DateOnly Month(string s)=>CostPeriod.Month(s,today,false);
        static bool Kind(string s)=>s is "电" or "水" or "燃气" or "蒸汽";
        static bool Price(decimal? v)=>v is >=0 and <=100000 && decimal.Round(v.Value,4)==v;
        switch(input)
        {
            case MeterRequest m:
                foreach(var key in new[]{"meter","workshop","point"})
                    Require(p.Need(key).Length<=48 && p[key]!.ToString()==p.Need(key) && !p.Str(key).Any(char.IsControl),"表号、车间和点位最长 48 字");
                Require(Kind(m.Kind) && m.Billing!=null && m.Gap is >=1 and <=48 && m.Limit is >=0 and <=100000000 &&
                    m.Night is >=0 and <=100000000 && m.Revision>=0,"请核对能源类型、计费用途、阈值和最大间隔");
                Require(m.Digest==null || (!m.Disconnect && m.Digest.Length==64 && m.Digest.All(Uri.IsHexDigit)),"请重新生成密钥");
                DateOnly? end=string.IsNullOrEmpty(m.End)?null:Month(m.End);
                var start=Month(m.Start);
                Require(end==null || end>=start,"末月不能早于启用月");
                await store.Energy.Configure(m,start,end,actor);
                note="能源表计 · "+m.Meter;
                break;
            case EnergyRateRequest r:
                Require(Kind(r.Kind) && Price(r.Normal) && Price(r.Peak) && Price(r.Valley) &&
                    r.Hours is {Length:24} && r.Hours.All(h=>h is '峰' or '平' or '谷') &&
                    (r.Kind=="电" || r.Hours.All(h=>h=='平')),"请核对费率（0 至 10 万，最多四位小数）与全天 24 小时时段");
                await store.Energy.Price(r,Month(r.Month),actor);
                note=r.Month+" · "+r.Kind+"费率";
                break;
            case MeterReadingRequest s:
                await store.Energy.Read(s,actor);
                note="累计抄表 · "+s.Meter;
                break;
            case EnergyPostRequest post:
                await store.Finance.LinkEnergy(CostPeriod.Month(post.Month,today,true),post,actor);
                note="确认能源费用 · "+post.Month;
                break;
            default: throw new Rule("能源操作无效");
        }
    }
}
