namespace Hegu.MES.Domain;

public sealed record BulkStock(decimal OnHand,decimal Held,decimal Remaining,bool Expired,bool Passed)
{
    public static void Duration(int minutes)
    {
        if(minutes is <1 or >525600)throw new Rule("暂存或延期时长须为 1 至 525600 分钟");
    }

    public static void Independent(string actor,string applicant)
    {
        if(actor==applicant)throw new Rule("申请或参与复检的人员不得审批",403);
    }

    public void RequireUsable()
    {
        if(Expired)throw new Rule("料体暂存到期，请隔离回库或复检并独立审批延期",409);
        if(!Passed)throw new Rule("料体质量异常，禁止使用",409);
    }

    public void Move(string action,decimal kg)
    {
        if(kg<=0 || kg>1000000000m || decimal.Round(kg,9)!=kg)throw new Rule("请输入有效千克数，最多九位小数");
        if(action=="退回")
        {
            if(kg>Remaining)throw new Rule("超过本批未灌装余量",409);
            return;
        }
        if(action is not ("申请报损" or "分装" or "领用"))throw new Rule("未知料体操作");
        if(action!="申请报损")RequireUsable();
        if(kg>OnHand-Held)throw new Rule("容器可用量不足或有待审报损",409);
    }

    public void Report(decimal delta,decimal caseKg)
    {
        if(delta>0)RequireUsable();
        if(caseKg<=0 || delta*caseKg>Remaining)throw new Rule("报工用量超出本批线边料体，请先领用",409);
    }
}
