namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using static Hegu.MES.Application.DecisionReport;

static class DecisionQuery
{
    static readonly JsonSerializerOptions Wire=new(JsonSerializerDefaults.Web);
    sealed record Line(int Id,string Name);
    sealed record Machine(string Code,string Name,string Line,int Open,bool Stopped,DateOnly Due);
    sealed record Week(string Code,int Bucket,decimal Qty);
    sealed record Cost(string Batch,string Product,string Run,bool Settled,decimal? Actual,decimal? Standard);

    public static async Task<object> Read(NpgsqlDataSource source,Staff user,DecisionRequest input,CancellationToken ct)
    {
        if(user.Role is not ("admin" or "leader" or "viewer" or "custom"))throw AccessProfile.Denied();
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        await db.Exec("set transaction read only");
        await db.Exec("set local statement_timeout='6s'");
        var menus=user.Role=="custom"?(await ScopedAccess.Load(db,user)).Roles.SelectMany(r=>r.Menus).ToHashSet():null;
        if(menus!=null && !menus.Contains("decisions"))throw AccessProfile.Denied();
        bool Menu(string key)=>menus?.Contains(key)??(key!="costing" || user.Role!="leader");
        var allowed=new List<string>();
        if(Menu("overview"))allowed.AddRange(["production","quality"]);
        if(Menu("equipment"))allowed.Add("equipment");
        if(Menu("planning"))allowed.Add("stock");
        if(Menu("costing"))allowed.Add("cost");
        var intent=DecisionIntent.Parse(input.Question,input.Days,input.Line);
        if(intent.Topic!="report" && !allowed.Contains(intent.Topic))throw AccessProfile.Denied();
        bool Show(string key)=>allowed.Contains(key) && (intent.Topic=="report" || intent.Topic==key);
        var identity=await db.Get("select site,name,production_date(now())::text today,current_date::text calendar from group_identity");
        var today=DateOnly.ParseExact(identity.Str("today"),"yyyy-MM-dd");
        var calendar=DateOnly.ParseExact(identity.Str("calendar"),"yyyy-MM-dd");
        var hi=intent.Today?today:today.AddDays(-1);
        var lo=hi.AddDays(1-intent.Days);
        var args=new{lo,hi,fromDay=lo.AddDays(-intent.Days),intent.Line,today,days=7};
        async Task<T[]> Rows<T>(string sql)
        {
            ct.ThrowIfCancellationRequested();
            var json=await db.Scalar("select coalesce(json_agg(t),'[]')::text from ("+sql+") t",args);
            return JsonSerializer.Deserialize<T[]>(json,Wire)!;
        }
        var lines=await Rows<Line>("select id,name from lines order by id");
        var names=lines.ToDictionary(r=>r.Id,r=>r.Name);
        if(intent.Line!=0 && !names.ContainsKey(intent.Line))throw new Rule("未找到该产线");
        var sections=new List<DecisionSection>();
        var series=new List<object>();
        if(Show("production") || Show("quality")){
            var rows=await Rows<LineDay>("select * from overview_daily(@fromDay,@hi,@line) order by day,line");
            foreach(var g in rows.Where(r=>r.Day>=lo).GroupBy(r=>r.Day)){
                var checks=g.Sum(r=>r.Checks);
                var failures=g.Sum(r=>r.Failures);
                series.Add(new{day=g.Key,boxes=g.Sum(r=>r.Boxes),checks,failures,rate=FailureRate(failures,checks),
                    pending=g.Sum(r=>r.Pending),downtime=g.Sum(r=>r.Downtime),shipped=g.Sum(r=>r.Shipped)});
            }
            if(Show("production"))sections.Add(Production(rows,names,lo,hi,intent.Today));
            if(Show("quality"))sections.Add(Quality(rows,names,lo,intent.Today));
        }
        if(Show("stock") && intent.Line==0){
            var data=JsonSerializer.Deserialize<PlanningQuery.Snapshot>(await db.Scalar(PlanningQuery.Sql,args),Wire)!;
            var history=await Rows<Week>("""
                select l.material code,(production_date(e.at)-(@today-56))/7 bucket,
                    sum(case when e.action='remainder' then -e.qty else e.qty end) qty
                from events e join lots l on l.code=e.lot
                where e.at>=shift_at(@today-56,false) and e.at<shift_at(@today,false)
                  and e.action in ('feed','sync','correct','reconcile','remainder','undoFeed')
                group by 1,2
                """);
            sections.Add(Stock(data,history));
        }
        if(Show("equipment")){
            var machines=await Rows<Machine>("""
                select m.code,m.name,l.name line,least(m.inspect_due,m.maintain_due) due,
                    (select count(*) from repair_jobs j where j.machine=m.code and j.status<>'已验收') as open,
                    exists(select 1 from machine_stops s where s.machine=m.code and s.ended is null) stopped
                from machines m join lines l on l.id=m.line
                where m.enabled and (@line=0 or m.line=@line) order by due,m.code
                """);
            var history=await Rows<Week>("""
                select machine code,(production_date(created)-(@today-56))/7 bucket,count(*) qty
                from repair_jobs j join machines m on m.code=j.machine
                where j.created>=shift_at(@today-56,false) and j.created<shift_at(@today,false)
                  and (@line=0 or m.line=@line) group by 1,2
                """);
            sections.Add(Equipment(machines,history,calendar));
        }
        if(Show("cost")){
            var costs=await Rows<Cost>("""
                with latest as (select code from cost_runs order by created desc,code limit 1)
                select b.code batch,b.product,c.run,coalesce(p.kind='结转',false) settled,c.actual,c.standard
                from batches b join orders o on o.code=b.wo
                left join cost_periods p on p.period=cost_month(b.closed)
                left join cost_results c on c.batch=b.code and c.run=case when p.kind='结转' then p.run else (select code from latest) end
                where b.closed>=shift_at(@lo,false) and b.closed<least(now(),shift_at(@hi+1,false))
                  and (@line=0 or o.line=@line) and not (b.rules ? 'wipMaterial')
                order by c.actual-c.standard desc nulls last,b.code
                """);
            sections.Add(Costs(costs));
        }
        return new {site=identity.Str("site"),factory=identity.Str("name"),at=DateTimeOffset.UtcNow,
            today,calendar,lo,hi,lines,intent,allowed,sections,series,alerts=sections.Sum(s=>s.Alerts)};
    }

    static decimal[] History(IEnumerable<Week> weeks)
    {
        var buckets=new decimal[8];
        foreach(var w in weeks)if(w.Bucket is >=0 and <8)buckets[w.Bucket]+=w.Qty;
        return buckets;
    }

    static DecisionSection Equipment(Machine[] machines,Week[] history,DateOnly calendar)
    {
        var lookup=history.ToLookup(r=>r.Code);
        var rows=machines.Select(m=>{
            var weeks=History(lookup[m.Code]);
            var model=WeeklyForecast.Fit(weeks);
            bool urgent=m.Open>0 || m.Stopped || m.Due<calendar;
            bool rising=model.Estimate>=1 && model.Estimate>weeks.Take(7).Average();
            return new DecisionFinding(m.Code+" · "+m.Name,model.Estimate is decimal n?$"预计 {n:0.##} 次":"暂不预测",
                $"{m.Line} · {(m.Stopped?"停机中":"无未结束停机")} · 未验收报修 {m.Open} 单 · 最近点检或保养到期 {m.Due:yyyy-MM-dd}",
                urgent?"先核对未完维修、停机或逾期点检保养。":rising?"预计报修数偏高，提前复核点检记录与备件。":"按设备计划执行点检和保养。",
                urgent?2:rising || m.Due<=calendar.AddDays(7)?1:0,weeks,model);
        }).ToArray();
        return DecisionSection.Create("equipment","设备故障风险",$"{rows.Count(r=>r.Priority==2)} 台需复核",
            $"在用 {rows.Length} 台 · 未来 7 日报修次数估计 · 有效预测 {rows.Count(r=>r.Forecast?.Estimate!=null)} 台",
            "设备台账与维修单 · 根据过去 8 个完整周的报修记录估计，不能确定故障发生时间。",rows);
    }

    static DecisionSection Costs(Cost[] costs)
    {
        var known=costs.Where(c=>c.Actual!=null && c.Standard!=null).ToArray();
        var delta=known.Sum(c=>c.Actual!.Value-c.Standard!.Value);
        var findings=costs.Select(c=>{
            var diff=c.Actual-c.Standard;
            return new DecisionFinding(c.Batch+" · "+c.Product,diff is null?"待补成本":$"差额 {diff:+0.00;-0.00;0.00} 元",
                $"实际 {c.Actual?.ToString("0.00")??"—"} 元 · 标准 {c.Standard?.ToString("0.00")??"—"} 元 · {(c.Settled?"已结转":"未结转")} {c.Run}",
                diff is null?"先补全成本参数并核算。":diff>0?"优先核对该批投料用量、采购单价与费用分摊。":"核对实际产出及标准定额是否仍适用。",
                diff>0?2:diff==null?1:0);
        });
        return DecisionSection.Create("cost","成本偏差",known.Length==0?"暂无可比批次":$"{delta:+0.00;-0.00;0.00} 元",
            $"可比 {known.Length} / {costs.Length} 批 · 超标准 {known.Count(x=>x.Actual>x.Standard)} 批 · 缺数据的批次未计入差额",
            "完工成品批次 · 实际成本减标准成本，优先使用当月有效结转，否则采用最近一次核算。",findings);
    }

    static DecisionSection Stock(PlanningQuery.Snapshot data,Week[] history)
    {
        if(data.Jobs?.Length>10000)
            return DecisionSection.Create("stock","物料与库存","待分段核对","计划分组超过一万，未生成局部建议。","请打开生产计划缩短日期范围。",[]);
        var plan=MaterialPlan.Build(data.Today,data.Items??[],data.Recipes??[],data.Stock??[],data.Jobs??[]);
        var needs=plan.Needs.ToLookup(x=>x.Material);
        var stocks=(data.Stock??[]).ToLookup(x=>x.Material);
        var incoming=(data.Incoming??[]).ToLookup(x=>x.Material);
        var usage=history.ToLookup(x=>x.Code);
        var rows=new List<DecisionFinding>();
        int shortCount=0,missing=0;
        foreach(var item in data.Items??[]){
            var code=item.Code;
            var available=stocks[code].Sum(r=>r.Qty);
            var expiring=stocks[code].Where(r=>r.Expires<data.Today.AddDays(7)).Sum(r=>r.Qty);
            var demand=needs[code].Sum(r=>r.Demand??0);
            var issue=needs[code].FirstOrDefault(r=>r.Issue!=null)?.Issue;
            var gap=needs[code].Sum(r=>r.Shortage??0)-IncomingSupply.Cover(data.Today,incoming[code],needs[code].Select(n=>(n.Day,n.Shortage??0)));
            var weeks=History(usage[code]);
            var fit=WeeklyForecast.Fit(weeks);
            if(!needs.Contains(code) && !usage.Contains(code) && available==0)continue;
            if(gap>0)shortCount++;
            if(issue!=null)missing++;
            var u=item.Unit;
            var prediction=fit.Estimate is decimal n?$"{n:0.###} {u}":"样本不足或有冲减";
            var demandLabel=needs[code].Any(n=>n.Demand==null)?$"已知计划需求 {demand:0.###} {u}（未齐）":$"计划需求 {demand:0.###} {u}";
            var advice=issue!=null?"先核对计划数据，"+issue:gap>0?
                (item.Kind=="半成品"?"复核半成品排产和放行时间。":"核对在途到货日后，由采购确认补货。"):
                expiring>0?"核对批次到期时间与先到期先出安排。":fit.Estimate>available?"历史消耗估计超过现存量，核实未排需求。":"按当前计划持续核对。";
            if(fit.Estimate>available && (expiring>0 || gap>0 || issue!=null))
                advice+=" 预计耗用超过现存量，请核实在途与排产。";
            rows.Add(new(code+" · "+item.Name,issue!=null?"待补标准":gap>0?$"缺 {gap:0.###} {u}":$"可用 {available:0.###} {u}",
                $"{demandLabel} · 可用 {available:0.###} {u} · 7 日内到期 {expiring:0.###} {u} · 预计净耗用 {prediction}",
                advice,gap>0 || issue!=null?2:expiring>0 || fit.Estimate>available?1:0,weeks,fit));
        }
        return DecisionSection.Create("stock","未来 7 日物料与库存",shortCount==0 && missing>0?"缺口待核":$"{shortCount} 种已知缺口",
            $"{data.Today:MM-dd} 至 {data.Today.AddDays(6):MM-dd} 全厂计划 · {missing} 种资料待核 · {rows.Count(r=>r.Forecast?.Estimate!=null)} 种可预测",
            "MRP 按效期、计划与已批在途计算缺口。历史净投料按入账日估计，独立展示，不与计划需求相加。",rows);
    }
}

