namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task Overview(IOperationRequest? input)
    {
        Require(wo=="" && batch=="" && lot=="" && qty==0,"预警不接受关联单据和库存数量");
        Require(p["revision"]!=null && p.Num("revision") is >=0 and <10000000,"请刷新后确认版本");
        var reason=p.Need("note");
        Require(reason.Length is >0 and <=200 && !reason.Any(char.IsControl),"请填写 1 至 200 字的说明");
        switch(input)
        {
            case OverviewRuleRequest r:
                Require(r.Enabled.HasValue && r.Line>0,"请选择产线与规则状态");
                OverviewLimit.Validate(r.Metric,r.Threshold);
                break;
            case OverviewActionRequest r:
                Require(r.Day.Year is >=1900 and <9999 && r.Line>0 && r.Observed>=0 && p["ruleVersion"]!=null,
                    "请选择有效预警");
                OverviewLimit.Validate(r.Metric,1);
                break;
            default:throw new Rule("未知运营操作");
        }
        note="运营中心 · "+action;
        await Event();logged=true;
        response["revision"]=await store.Overview.Record(input!,id,staff);
    }
}
