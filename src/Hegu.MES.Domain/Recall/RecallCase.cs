namespace Hegu.MES.Domain;

public sealed record RecallCase(string Status, string OpenedBy, string ConfirmedBy, bool Isolated)
{
    public string Review(string reviewer, bool confirm)
    {
        if (Status != "隔离中") throw new Rule("已确认的召回不能撤销");
        if (OpenedBy == reviewer) throw new Rule("请由另一位质检员或管理员独立复核", 403);
        return confirm ? "召回中" : "已排除";
    }
    public void RequireConfirmed()
    {
        if (Status != "召回中") throw new Rule("请先完成召回复核");
    }
    public void CheckClosure(string reviewer)
    {
        RequireConfirmed();
        if (ConfirmedBy == reviewer) throw new Rule("请由确认召回以外的质检员或管理员复核结案", 403);
        if (!Isolated) throw new Rule("请先核实厂内隔离数量");
    }
    public static void CheckRecovery(bool notified, decimal shipped, decimal recovered, decimal disposed, int quantity)
    {
        if (!notified) throw new Rule("请先登记客户通知凭证");
        if (quantity <= 0 || quantity + recovered + disposed > shipped) throw new Rule("超过该出货单待核销数量");
    }
}
