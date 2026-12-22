namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    static DateOnly PlanDay(string? value,bool historical=false)
    {
        var today=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));
        if (!DateOnly.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var day)
            || (!historical && (day<today || day>today.AddYears(3)))) throw new Rule("请选择今天起三年内的有效日期");
        return day;
    }
    async Task Planning(IOperationRequest? request)
    {
        Require(batch=="" && lot=="" && (wo=="" || request is MovePlanRequest),"计划操作不可附带其他单据");
        var repo=store.Planning;
        switch (request)
        {
            case SaleRequest sale:
                var code=Code("SD");
                await store.Development.EnsureAvailable(p.Need("product"));
                await repo.CreateSale(code,p.Need("customer"),p.Need("product"),Units,PlanDay(sale.Due));
                response["sale"]=code;
                note=$"销售订单 {code} · {sale.Customer} · {sale.Product} · {sale.Due}";
                break;
            case CancelSaleRequest:
                await repo.Cancel(p.Need("sale"));
                note=$"取消 {p.Need("sale")} · {p.Need("note")}";
                break;
            case PlanOrderRequest plan:
                wo=Code("MO");
                var source=p.Str("sale");
                await store.Development.EnsureAvailable(p.Need("product"));
                await repo.Schedule(wo,p.Need("product"),p.Int("line"),PlanDay(plan.Day),Units,source==""?null:source);
                response["wo"]=wo;
                note=$"排产 {source} · {plan.Product} · {plan.Line} 号线 · {plan.Day}";
                break;
            case MovePlanRequest move:
                await repo.Move(p.Need("wo"),p.Int("line"),PlanDay(move.Day),p.Int("previousLine"),PlanDay(move.PreviousDay,true));
                note=$"改排 {move.PreviousDay} {move.PreviousLine} 号线 → {move.Day} {move.Line} 号线";
                break;
            case CapacityRequest cap:
                Require(p.Str("boxes")!="" && cap.Boxes is >=0 and <=10000000,"请输入日容量，停产填零");
                await repo.Capacity(p.Int("line"),PlanDay(cap.Day),cap.Boxes);
                note=$"产能 {cap.Day} · {cap.Line} 号线 · {cap.Boxes} 箱";
                break;
            case StandardsRequest std:
                var sku=p.Need("product");
                var parts=await repo.Components(sku);
                var recipe=Recipe.Create(string.Join(",",parts),p.Need("rates"));
                Require(recipe.Materials.SequenceEqual(parts) && recipe.Rates.Values.All(v=>v<=10000000 && decimal.Round(v,6)==v),"请逐项填写标准用量，最多六位小数");
                await repo.Standards(sku,recipe.Rates,std.Preferred);
                note=$"计划标准 {sku} · {std.Rates}"+(std.Preferred?" · 优先生产配方":"");
                break;
            default: throw new Rule("计划指令无效");
        }
    }
}
