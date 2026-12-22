namespace Hegu.MES.Domain;

public sealed record WorkOrder(string State, int Plan, int Produced)
{
    public void Start(bool lineBusy)
    {
        if (State != "待开工") throw new Rule("该工单不可重复开工");
        if (lineBusy) throw new Rule("该产线已有在产工单");
    }
    public int Split(string mode)
    {
        if (mode is not ("同版分批" or "原单换版" or "拆分工单")) throw new Rule("请选择分批方式");
        if (Produced >= Plan) throw new Rule("工单计划已达成，请完工后新建工单");
        return Plan - Produced;
    }
}
