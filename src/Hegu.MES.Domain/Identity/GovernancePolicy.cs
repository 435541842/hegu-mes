namespace Hegu.MES.Domain;

public static class GovernancePolicy
{
    public static void Check(int threshold,int retention)
    {
        if(threshold is <3 or >30 || retention is <7 or >3650)
            throw new Rule("预警阈值为 3 至 30 次，会话保留期为 7 至 3650 天");
    }
    public static string Reason(string? reason)
    {
        var value=reason?.Trim();
        if(value is not {Length:>=4 and <=200} || value.Any(char.IsControl))
            throw new Rule("请填写 4 至 200 字的处理依据，不要填写口令或密钥");
        return value;
    }
    public static bool FixedExporter(string role)=>role is "admin" or "leader" or "warehouse" or "viewer" or "qc";
}
