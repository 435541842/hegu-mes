namespace Hegu.MES.Domain;

public sealed record PrintJob(string Status, int Revision, int Requested)
{
    public void CheckAction(string action, int revision)
    {
        if (revision != Revision) throw new Rule("任务已改派，请重新核对", 409);
        if (action == "reroute")
        {
            if (Status is "待核实" or "待核对") throw new Rule("请先核实实际出标张数");
            return;
        }
        if (Status == "待恢复" || action == "printcheck" && Status != "待打印") throw new Rule("请先分配可用的打印机");
    }
    public bool NeedsEvidence(int printed)
    {
        if (printed < 0 || printed > Requested) throw new Rule("超出申请张数");
        return printed == 0 || Status == "待核实" || Status == "待核对" && printed < Requested;
    }
}
