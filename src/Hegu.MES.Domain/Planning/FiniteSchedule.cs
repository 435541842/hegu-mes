namespace Hegu.MES.Domain;

// All clock values are minutes after midnight in the factory calendar.
public record ShiftCrew(DateOnly Day,int People);
public record ScheduleLine(int Line,int Revision,bool Enabled,string[] Products,string Machine,
    int Start,int End,int Speed,int People,int Required,int Setup,int Clean,ShiftCrew[] Calendar,bool UseRoster=false,string[]? RequiredStations=null,ShiftCrew[]? Staffing=null)
{
    public void Validate()
    {
        if(RequiredStations is {Length:>80} || RequiredStations?.Any(string.IsNullOrWhiteSpace)==true || Line<1 || Revision<0 || Products is not {Length:>=1 and <=200} ||
            Products.Any(p=>string.IsNullOrWhiteSpace(p)||p.Length>80||p.Trim()!=p) ||
            Products.Distinct().Count()!=Products.Length || Machine is null || Machine.Length>80 ||
            Start<0 || End>1440 || Start>=End || Speed is <1 or >100000 ||
            People is <0 or >10000 || Required is <1 or >10000 || Setup is <0 or >720 || Clean is <1 or >720 ||
            Calendar is not {Length:<=31} || Calendar.Any(c=>c==null||c.People is <0 or >10000) ||
            Calendar.Select(x=>x.Day).Distinct().Count()!=Calendar.Length)
            throw new Rule("请核对适用品种、单日班次、箱速、人员及换线清洗分钟数，出勤日期不可重复");
    }
}
public record ScheduleMachine(string Code,string Name,int Line,string Unit,decimal Ideal,bool Enabled,bool Down);
public record ScheduleProduct(string Code,string Name,string[] Bom,Dictionary<string,decimal> Rates,
    int? Version,string[]? Allergens,bool Stopped,bool Changed);
public record ScheduleJob(string Code,string Product,int Line,int Boxes,DateOnly Day,DateOnly Due,string? Sale);
public record ScheduleStock(string Material,DateOnly Expires,decimal Qty);
public record ScheduleLimit(int Line,DateOnly Day,int Boxes);
public record ScheduleTail(int Line,string Product,int? Version,string[]? Allergens);
public record ScheduleHold(string Material,decimal? Qty);
public record ScheduleData(DateOnly Today,int Minute,int Days,int Revision,ScheduleLine[] Profiles,
    ScheduleMachine[] Machines,ScheduleProduct[] Products,ScheduleJob[] Jobs,ScheduleStock[] Stock,
    ScheduleLimit[] Limits,ScheduleTail[] Tails,int[] Busy,ScheduleHold[] Holds);
public record Slot(ScheduleJob Job,int Line,DateOnly Day,int Start,int Setup,int Clean,int End,int Late,int? Version);
public record Waiting(ScheduleJob Job,string Reason);
public record ScheduleResult(string Strategy,Slot[] Slots,Waiting[] Waiting)
{
    public int Late=>Slots.Count(t=>t.Late>0);
    public long Boxes=>Slots.Sum(t=>(long)t.Job.Boxes);
    public int Lost=>Slots.Sum(t=>t.Setup+t.Clean);
    public int Moves=>Slots.Count(t=>t.Line!=t.Job.Line || t.Day!=t.Job.Day);
}

public static class FiniteSchedule
{
    public static readonly string[] Strategies=["交期优先","减少换线","短单优先"];
    sealed class Lane(ScheduleLine config,ScheduleTail? tail,decimal seconds)
    {
        public ScheduleLine Config=>config;
        public DateOnly LastDay;
        public int End;
        public int Produced;
        public ScheduleTail? Last=tail;
        public int Minutes(int boxes)=>(int)Math.Min(1441m,Math.Ceiling(Math.Max(boxes*60m/config.Speed,boxes*seconds/60m)));
        public void Append(Slot slot,ScheduleProduct product)
        {
            Produced=(LastDay==slot.Day?Produced:0)+slot.Job.Boxes;
            LastDay=slot.Day;
            End=slot.End;
            Last=new(config.Line,product.Code,product.Version,product.Allergens);
        }
    }
    // Expiry buckets are consumed only after all ingredients and a shift are available.
    sealed class Balance(IEnumerable<ScheduleStock> stock)
    {
        readonly Dictionary<string,SortedDictionary<DateOnly,decimal>> quantities=stock.GroupBy(s=>s.Material)
            .ToDictionary(g=>g.Key,g=>new SortedDictionary<DateOnly,decimal>(g.GroupBy(s=>s.Expires)
                .ToDictionary(x=>x.Key,x=>x.Sum(s=>s.Qty))));
        public decimal Available(string code,DateOnly day)=>quantities.TryGetValue(code,out var buckets)
            ?buckets.Where(x=>x.Key>=day).Sum(x=>x.Value):0;
        public void Take(string code,DateOnly day,decimal amount)
        {
            if(!quantities.TryGetValue(code,out var buckets))return;
            foreach(var key in buckets.Keys.Where(x=>x>=day).ToArray())
            {
                var used=Math.Min(buckets[key],amount);
                buckets[key]-=used;
                amount-=used;
                if(amount==0)break;
            }
        }
    }
    public static string? Block(ScheduleData d,ScheduleLine line)
    {
        if(!line.Enabled)return "未启用";
        if(d.Busy.Contains(line.Line))return "有在制工单";
        if(line.Machine=="")return null;
        var m=d.Machines.FirstOrDefault(m=>m.Code==line.Machine && m.Line==line.Line);
        if(m is null || !m.Enabled || m.Unit!="箱")return "设备不可用或非箱计量";
        return m.Down?"设备停机或维修中":null;
    }
    public static ScheduleResult Build(ScheduleData d,string strategy,string urgent)
    {
        if(!Strategies.Contains(strategy))throw new Rule("请选择有效调度策略");
        if(d.Jobs.Length>500)throw new Rule("范围内超过 500 张待开工单，请缩短排期或分批启用产线");
        if(urgent!="" && !d.Jobs.Any(j=>j.Code==urgent))throw new Rule("插单工单不在当前待排范围",409);
        var products=d.Products.ToDictionary(p=>p.Code);
        var lanes=d.Profiles.Where(l=>Block(d,l)==null).Select(l=>new Lane(l,
            d.Tails.FirstOrDefault(t=>t.Line==l.Line),d.Machines.FirstOrDefault(m=>m.Code==l.Machine)?.Ideal??0)).ToArray();
        var limits=d.Limits.ToDictionary(l=>(l.Line,l.Day),l=>l.Boxes);
        var stock=new Balance(d.Stock);
        foreach(var h in d.Holds)stock.Take(h.Material,d.Today,h.Qty??decimal.MaxValue);
        var slots=new List<Slot>();
        var pending=new List<Waiting>();
        var firstDue=d.Jobs.GroupBy(j=>j.Product).ToDictionary(g=>g.Key,g=>g.Min(j=>j.Due));
        var queue=d.Jobs.OrderByDescending(j=>j.Code==urgent);
        queue=strategy switch{
            "减少换线"=>queue.ThenBy(j=>firstDue[j.Product]).ThenBy(j=>j.Product,StringComparer.Ordinal),
            "短单优先"=>queue.ThenBy(j=>j.Boxes),
            _=>queue
        };
        foreach(var job in queue.ThenBy(j=>j.Due).ThenBy(j=>j.Day).ThenBy(j=>j.Code,StringComparer.Ordinal))
        {
            var p=products[job.Product];
            if(p.Stopped||p.Changed){pending.Add(new(job,p.Stopped?"成品已停用":"原料声明或净重变化，须重新转产"));continue;}
            var missing=p.Bom.Where(m=>p.Rates.GetValueOrDefault(m)<=0).ToArray();
            if(p.Bom.Length==0||missing.Length!=0){pending.Add(new(job,"用量标准缺失 "+string.Join("、",missing)));continue;}
            var choices=lanes.Where(l=>l.Config.Products.Contains(p.Code)).ToArray();
            if(choices.Length==0)
            {
                var reason=d.Profiles.Where(l=>l.Products.Contains(p.Code)).Select(l=>Block(d,l)).FirstOrDefault();
                pending.Add(new(job,reason??"未配置适用产线"));continue;
            }
            string? Short(DateOnly day)
            {
                foreach(var m in p.Bom)
                {
                    if(d.Holds.Any(h=>h.Material==m && h.Qty==null))return "在制工单缺用量标准 "+m;
                    var gap=p.Rates[m]*job.Boxes-stock.Available(m,day);
                    if(gap>0)return $"缺料 {m} · 缺 {gap:0.######}";
                }
                return null;
            }
            if(Short(d.Today) is {} shortage){pending.Add(new(job,shortage));continue;}
            Lane? selected=null;
            Slot? best=null;
            bool crew=false,capacity=false;
            string? expired=null;
            for(int dayIndex=0;dayIndex<d.Days && best==null;dayIndex++)
            {
                var day=d.Today.AddDays(dayIndex);
                if(dayIndex>0 && Short(day) is {} gap){expired="有效期不足 · "+gap;break;}
                foreach(var lane in choices)
                {
                    var line=lane.Config;
                    if(day<lane.LastDay || (line.UseRoster ? line.Staffing?.FirstOrDefault(c=>c.Day==day)?.People??0 : line.Calendar.FirstOrDefault(c=>c.Day==day)?.People??line.People)<line.Required)continue;
                    crew=true;
                    var produced=day==lane.LastDay?lane.Produced:0;
                    if(limits.TryGetValue((line.Line,day),out var cap) && produced+job.Boxes>cap)continue;
                    capacity=true;
                    var prev=lane.Last;
                    bool change=prev==null||prev.Product!=p.Code||prev.Version!=p.Version;
                    bool clean=prev?.Allergens==null||p.Allergens==null||!prev.Allergens.ToHashSet().SetEquals(p.Allergens);
                    int setup=change?line.Setup:0,wash=clean?line.Clean:0;
                    int start=Math.Max(day==lane.LastDay?lane.End:line.Start,dayIndex==0?d.Minute:0);
                    var duration=lane.Minutes(job.Boxes);
                    if(duration>line.End-start-setup-wash)continue;
                    var slot=new Slot(job,line.Line,day,start,setup,wash,start+setup+wash+duration,
                        Math.Max(0,day.DayNumber-job.Due.DayNumber),p.Version);
                    (int,int,int,int) Rank(Slot s)=>(strategy=="减少换线"?s.Clean+s.Setup:0,s.End,s.Line==job.Line?0:1,s.Line);
                    if(best==null||Rank(slot).CompareTo(Rank(best))<0){best=slot;selected=lane;}
                }
            }
            if(best==null){pending.Add(new(job,expired??(!crew?"人员不足或必需工位未覆盖":!capacity?"日产能不足":"班次余时不足，请拆单或扩展排期")));continue;}
            foreach(var m in p.Bom)stock.Take(m,best.Day,p.Rates[m]*job.Boxes);
            selected!.Append(best,p);
            slots.Add(best);
        }
        return new(strategy,slots.OrderBy(s=>s.Day).ThenBy(s=>s.Line).ThenBy(s=>s.Start).ToArray(),pending.ToArray());
    }
}
