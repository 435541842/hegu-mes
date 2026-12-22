namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task Group(IOperationRequest? input)
    {
        Require(wo=="" && batch=="" && lot=="" && qty==0 && p.Need("note").Length<=200,"请核对集团操作字段");
        DateOnly? day=null;
        switch(input)
        {
            case GroupNodeRequest r:
                Require(GroupWorkflow.Code(r.Code) && r.Factory!=null && p.Need("name").Length<=60 &&
                    !r.Name.Any(char.IsControl),"组织编码须为 2 至 24 位大写字母、数字或短横线，以字母开头");
                break;
            case FactoryGrantRequest r:
                Require(r.Revision>=0 && r.Enabled!=null && p.Need("login").Length<=80,"请核对账号及授权版本");
                break;
            case GroupCatalogRequest r:
                Require(r.Recipe!=null && p.Need("code").Length<=80,"请选择物料或配方");
                break;
            case GroupRouteRequest r:
                Require(r.Origin!=r.Destination && r.Amount is >0 and <=10000000 && decimal.Round(r.Amount,3)==r.Amount,
                    "请选择不同工厂，调拨数量为正，最多三位小数");
                break;
            case GroupPlanRequest r:
                day=PlanDay(r.Day);
                Require(r.Line>0 && r.Boxes is >0 and <=10000000,"请核对产线与计划箱数");
                break;
            case GroupDecisionRequest r: Require(r.Reject!=null && r.Revision>=0,"请确认处理意见与版本");break;
            case GroupShipRequest r: Require(r.Reject!=null && r.Revision>=0 && (r.Reject.Value || p.Need("sourceLot").Length<=80),"请核对出库批号与单据版本");break;
            default: throw new Rule("集团操作无效");
        }
        var result=await store.Group.Execute(action,input,staff,day);
        lot=result.Str("lot");qty=result.Num("qty");wo=result.Str("wo");
        note=result.Str("ticket")+" · "+p.Need("note");
        foreach(var (key,value) in result)response[key]=value?.DeepClone();
    }
}
