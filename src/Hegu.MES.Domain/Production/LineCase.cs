namespace Hegu.MES.Domain;

public sealed record LineCase(string Owner, string Applicant, bool Closed)
{
    public static bool SuspendedCommand(string action) => action is "start" or "issue" or "feed" or "reserve"
        or "sync" or "report" or "confirm" or "pack" or "label" or "handover" or "correct"
        or "close" or "split" or "print";

    public LineCase Advance(string action, string actor, bool obstructed)
    {
        if (Closed) throw new Rule("该单已复产",409);
        if (action=="takeover" && actor!=Owner && Applicant=="") return this with {Owner=actor};
        if (action is "progress" or "request" or "withdraw")
        {
            if (Owner!=actor) throw new Rule("请由当前责任人操作或先接管",403);
            if (action=="withdraw" && Applicant==actor) return this with {Applicant=""};
            if (Applicant=="")
            {
                if (action=="progress") return this;
                if (action=="request")
                {
                    Check(obstructed);
                    return this with {Applicant=actor};
                }
            }
        }
        if (action is "approve" or "reject" && Applicant!="")
        {
            if (Applicant==actor) throw new Rule("复产申请必须由另一位授权人员复核",403);
            if (action=="reject") return this with {Applicant=""};
            Check(obstructed);
            return this with {Closed=true};
        }
        throw new Rule("当前停线单状态不支持此操作",409);
    }

    static void Check(bool obstructed)
    {
        if (obstructed) throw new Rule("存在未解除的现场风险或未核账授权，请刷新阻断清单",409);
    }
}
