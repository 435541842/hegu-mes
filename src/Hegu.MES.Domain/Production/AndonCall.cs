namespace Hegu.MES.Domain;

public sealed record AndonRole(bool Call, bool Handle, bool Dispatch, bool Configure)
{
    public static AndonRole For(string role) => new(
        role is "admin" or "leader" or "operator" or "worker",
        role is "admin" or "leader" or "operator" or "warehouse" or "qc" or "mechanic",
        role is "admin" or "leader",role=="admin");
}

public sealed record AndonCall(string Caller, string Owner, string State)
{
    public static bool ValidKind(string kind) => kind is "缺料" or "设备" or "质量" or "其他";

    public AndonCall Advance(string action,string actor,AndonRole role,string target="",int rating=0)
    {
        if (State is "已关闭" or "已撤销") throw new Rule("该安灯单已结束",409);
        if (action!="rate" && rating!=0) throw new Rule("仅现场评价可填写评分");
        var waiting=State=="待响应";
        var review=role.Dispatch || (actor==Caller && role.Call);
        switch(action)
        {
            case "assign" when waiting || State=="处理中":
                if (!role.Dispatch) throw AccessProfile.Denied();
                if (string.IsNullOrWhiteSpace(target) || target==Caller || target==Owner)
                    throw new Rule("请选择呼叫人和当前负责人以外的有效处理人");
                return this with {Owner=target};
            case "accept" when waiting:
                if (!role.Handle || actor==Caller || (Owner!="" && Owner!=actor)) throw AccessProfile.Denied();
                return this with {Owner=actor,State="处理中"};
            case "progress" or "resolve" when State=="处理中":
                if (!role.Handle || actor!=Owner) throw AccessProfile.Denied();
                return action=="resolve" ? this with {State="待评价"} : this;
            case "rate" or "rework" when State=="待评价":
                if (!review || actor==Owner) throw AccessProfile.Denied();
                if (action=="rate" && rating is <1 or >5) throw new Rule("请选择 1 至 5 分");
                return this with {State=action=="rate" ? "已关闭" : "处理中"};
            case "cancel" when waiting:
                if (!review) throw AccessProfile.Denied();
                return this with {State="已撤销"};
            default: throw new Rule("当前安灯状态不支持该操作",409);
        }
    }
}
