namespace Hegu.MES.Domain;

public sealed record OperationsAlert(string State, string Owner, bool Active)
{
    public OperationsAlert Handle(string actor, string action)
    {
        if (State == "已关闭") throw new Rule("告警已关闭", 409);
        if (action == "认领" && State == "待认领") return this with { State = "处理中", Owner = actor };
        if (action == "接管" && State == "处理中" && Owner != actor) return this with { Owner = actor };
        if (action == "提交处理" && State == "处理中")
        {
            if (Owner != actor) throw new Rule("仅当前责任人可提交处理", 403);
            return this with { State = "待复核" };
        }
        if (State == "待复核" && action is "退回" or "复核关闭")
        {
            if (Owner == actor) throw new Rule("处理人不能复核自己的告警", 403);
            if (action == "退回") return this with { State = "处理中" };
            if (Active) throw new Rule("告警源仍未恢复，请核查后再复核", 409);
            return this with { State = "已关闭" };
        }
        throw new Rule("当前告警状态不支持该操作", 409);
    }

    public OperationsAlert Detect(bool active) => this with
    {
        Active = active,
        State = active && !Active && State == "待复核" ? "处理中" : State
    };
}
