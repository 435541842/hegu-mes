namespace Hegu.MES.Domain;

public static class ExpansionReview
{
    public const string Item = "扩线准入", Issue = "试运行异常";
    public static bool Open(string? state) => state is "整改" or "提交复验" or "复验退回";

    public static void Correct(LaunchEntry? last, string decision, string actor, bool pilot)
    {
        if (!pilot && !Open(last?.Decision)) throw new Rule("请先签核试点",409);
        if (last?.Decision=="提交复验")
        {
            if (decision is not ("通过" or "复验退回")) throw new Rule("须先复验",409);
            if (last.Actor==actor) throw new Rule("不能自行复验",403);
            return;
        }
        if (decision=="整改") return;
        if (last?.Decision is not ("整改" or "复验退回") || decision!="提交复验")
            throw new Rule("请先登记试运行异常并指派责任人",409);
        if (last.Owner!=actor) throw new Rule("请由整改责任人提交",403);
    }

    public static void Check(LaunchEntry? last, string decision, string actor, string owner,
        bool qualified, bool unchanged)
    {
        if (decision=="撤回" && last?.Decision is "通过" or "签核") return;
        if (last?.Decision=="签核") throw new Rule("须先撤回扩线准入",409);
        if (!qualified) throw new Rule("请先核对整班记录、整改、试点范围及全厂就绪状态",409);
        if (decision=="通过") return;
        if (decision!="签核") throw new Rule("当前扩线阶段不支持该动作",409);
        if (last?.Decision!="通过" || !last.Fresh || !unchanged)
            throw new Rule("核账未通过、已过期或班次证据变化，请重新核账",409);
        if (actor==last.Actor || actor==owner)
            throw new Rule("请由核账人和整改人之外的管理员独立审批",403);
    }
}
