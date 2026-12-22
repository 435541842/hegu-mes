namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task Finance(IOperationRequest? input)
    {
        Require(batch=="" && lot=="" && wo=="" && qty==0,"请核对财务操作的单据字段");
        var reason=p.Need("note");
        Require(reason.Length<=300,"说明最多 300 字");
        var today=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));
        switch(input)
        {
            case PayableRequest post:
                var due=PlanDay(post.Due,true);
                Require(due>=today.AddYears(-10) && due<=today.AddYears(5),"请核对付款到期日");
                await store.Finance.Post(id,p.Need("po"),post.Statement,post.Revision,"确认",0,"",today,due,actor,reason);
                note="确认应付 · "+post.Po;
                break;
            case VoucherRequest entry:
                var kind=p.Need("kind");
                Require(action=="payment" ? kind is "付款" or "退款" : kind is "发票" or "红字","凭证类型不匹配");
                var reference=p.Need("reference");
                Require(reference.Length<=80 && !reference.Any(char.IsControl),"请核对凭证号，最多 80 字");
                var booked=PlanDay(entry.Booked,true);
                Require(booked<=today && booked>=today.AddYears(-10),"请核对凭证日期，不能晚于今天");
                var approval=await store.Finance.Post(id,p.Need("po"),entry.Statement,entry.Revision,kind,entry.Amount,reference,booked,null,actor,reason);
                if(approval!=null){
                    response["workflow"]=approval;
                    response["status"]="待审批";
                    note=kind+"申请待审批 · "+entry.Po;
                }else note=kind+"登记 · "+entry.Po;
                break;
            case CostInputRequest cost:
                var type=p.Need("kind");
                Require(type is "批号价" or "标准价" or "加工费","请选择成本类型");
                var price=WarehousePolicy.DecimalValue(p.Need("price"),4,true);
                decimal labor=0,overhead=0;
                if(type=="加工费")
                {
                    labor=WarehousePolicy.DecimalValue(p.Need("labor"),2,true);
                    overhead=WarehousePolicy.DecimalValue(p.Need("overhead"),2,true);
                }
                await store.Finance.SetCost(type,p.Need("target"),cost.Revision,price,labor,overhead,actor,reason);
                note=type+" · "+cost.Target;
                break;
            case CostPoolRequest pool:
                var month=CostPeriod.Month(pool.Month,today,false);
                CostPeriod.Pool(pool.Basis,pool.Labor,pool.Depreciation,pool.Water,pool.Power);
                await store.Finance.Pool(month,pool,actor,reason);
                note="月度分摊 · "+pool.Month+" · "+pool.Basis;
                break;
            case CostPeriodRequest journal:
                var period=CostPeriod.Month(journal.Month,today,true);
                var reopen=action=="costReopen";
                var voucher=Code(reopen?"REV":"JV");
                var snapshot=reopen?p.Need("run"):Code("COST");
                await store.Finance.Journal(id,period,journal.Revision,p.Need("run"),snapshot,voucher,reopen,actor,reason);
                response["voucher"]=voucher;
                response["run"]=snapshot;
                note=$"{journal.Month} · {(reopen?"反结":"结转")} · {voucher}";
                break;
            case CostRunRequest:
                var run=Code("COST");
                response["count"]=await store.Finance.Calculate(run,actor,reason);
                response["run"]=run;
                note="成本核算 · "+run;
                break;
            default:throw new Rule("未知财务单据");
        }
    }
}
