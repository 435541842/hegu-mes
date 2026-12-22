namespace Hegu.MES.Domain;

public record PlanItem(string Code, string Name, string Kind, string Unit, int Days);
public record Formula(string Code, string Name, string[] Bom, Dictionary<string, decimal> Rates,
    string? Output, int Pack, bool Preferred = false, bool Stopped = false);
public record PlanStock(string Material, DateOnly Expires, decimal Qty);
public record Requirement(string Code, string Product, DateOnly Day, int Line, decimal Boxes, string State,
    string? Sale = null, int Count = 1, Dictionary<string,decimal>? Covered = null,
    decimal CurrentOutput = 0, DateOnly? Started = null, decimal Supply = 0, Formula? Snapshot = null);
public record Need(string Source, DateOnly Day, string Product, int Level, string Material,
    decimal? Demand, decimal Stock, decimal Expected, decimal? Shortage, string? Make, decimal Cases, string? Issue);
public record Readiness(Requirement Job, string Status);
public record ProjectionPlan(List<Readiness> Jobs, List<Need> Needs);

public static class MaterialPlan
{
    sealed class Balance(DateOnly from, DateOnly until, decimal qty)
    {
        public DateOnly From => from;
        public DateOnly Until => until;
        public decimal Left = qty;
    }

    // Dated balances are consumed once across all orders. Anticipated production
    // can reduce proposals, but cannot certify physical availability.
    public static ProjectionPlan Build(DateOnly today, PlanItem[] items, Formula[] recipes, PlanStock[] lots, Requirement[] jobs)
    {
        var materials = items.ToDictionary(x => x.Code);
        var products = recipes.ToDictionary(x => x.Code);
        var producers = recipes.Where(x => x.Output != null).ToLookup(x => x.Output!);
        var available = lots.GroupBy(x => x.Material).ToDictionary(g => g.Key,
            g => g.OrderBy(x => x.Expires).Select(x => new Balance(today,x.Expires,x.Qty)).ToList());
        var inbound = new Dictionary<string,List<Balance>>();
        var needs = new List<Need>();
        var readiness = new List<Readiness>();
        // Same-day production is tentative even if the consuming order sorts first.
        foreach (var job in jobs.OrderBy(x=>x.Day))
        {
            var recipe = job.Snapshot ?? products[job.Product];
            var day = job.State=="生产中" || job.Day < today ? today : job.Day;
            if (recipe.Output is string output && job.Supply > 0)
            {
                var key = materials[output];
                Credit(output,day,(job.Started ?? day).AddDays(key.Days),job.Supply * recipe.Pack);
            }

        }
        foreach (var job in jobs.OrderBy(x => x.State=="生产中" ? 0 : 1).ThenBy(x => x.Day).ThenBy(x => x.State switch { "生产中" => 0, "待排产" => 2, _ => 1 })
                     .ThenBy(x => x.Code,StringComparer.Ordinal))
        {
            var day = job.State=="生产中" || job.Day < today ? today : job.Day;
            var recipe = job.Snapshot ?? products[job.Product];
            var status = "齐套";
            Expand(recipe,job.Boxes + job.CurrentOutput,0);
            readiness.Add(new(job,status));
            void Expand(Formula formula, decimal cases, int depth)
            {
                foreach (var code in formula.Bom)
                {
                    if (needs.Count >= 50000 || depth >= 32) throw new Rule("展开超过 5 万行或 32 层，请缩短计划窗口或检查配方");
                    if (!formula.Rates.TryGetValue(code,out var rate) || rate <= 0)
                    {
                        needs.Add(new(job.Code,day,formula.Code,depth,code,null,0,0,null,null,0,"缺少每箱标准用量"));
                        status = "待补标准";
                        continue;
                    }
                    if (rate > 10000000 || cases > 10000000000000m) throw new Rule("需求量过大，请检查标准用量与包装数");
                    var demand = Math.Max(0,rate * cases - (depth == 0 ? job.Covered?.GetValueOrDefault(code) ?? 0 : 0));
                    var stock = Take(available,code,demand,day);
                    var due = Take(inbound,code,demand-stock,day);
                    var gap = demand-stock-due;
                    if (depth == 0 && status != "待补标准")
                    {
                        if (gap > 0) status = "缺料";
                        else if (due > 0 && status == "齐套") status = "待入库";
                    }
                    Formula? make = null;
                    decimal boxes = 0;
                    string? issue = null;
                    if (gap > 0 && materials[code].Kind == "半成品")
                    {
                        var options = producers[code];
                        make = options.FirstOrDefault(x => x.Preferred) ?? (options.Count()==1 ? options.First() : null);
                        if (make == null)
                        {
                            issue = options.Any() ? "需指定生产配方" : "未建生产配方";
                            status = "待补标准";
                        }
                        else
                        {
                            boxes = decimal.Ceiling(gap / make.Pack);
                            Credit(code,day,day.AddDays(materials[code].Days),boxes*make.Pack-gap);
                        }
                    }
                    needs.Add(new(job.Code,day,formula.Code,depth,code,demand,stock,due,gap,make?.Code,boxes,issue));
                    if (make != null) Expand(make,boxes,depth+1);
                }
            }
        }
        return new(readiness,needs);

        void Credit(string code,DateOnly from,DateOnly until,decimal qty)
        {
            if (qty<=0 || from>until) return;
            if (!inbound.TryGetValue(code,out var list)) inbound[code]=list=[];
            list.Add(new(from,until,qty));
        }
    }

    static decimal Take(Dictionary<string,List<Balance>> pool,string code,decimal qty,DateOnly day)
    {
        if (qty<=0 || !pool.TryGetValue(code,out var list)) return 0;
        decimal taken = 0;
        foreach (var b in list)
        {
            if (b.From>day || b.Until<day || b.Left<=0) continue;
            var part = Math.Min(b.Left,qty-taken);
            b.Left-=part;
            taken+=part;
            if (taken==qty) break;
        }
        list.RemoveAll(b=>b.Left==0 || b.Until<day);
        return taken;
    }
}
