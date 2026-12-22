namespace Hegu.MES.Domain;

public sealed record LaunchHealth(bool SchemaCurrent, bool Writable, bool Worker, bool Replicas,
    bool OpenGrants, bool Recalls, bool Issues, bool PrintFailures, bool ErpDifferences,
    bool Frozen=false,bool Paused=false,bool Downtime=false,bool Urgent=false)
{
    public string[] Blockers(bool demo)
    {
        List<string> risks = [];
        if (!SchemaCurrent || !Writable) risks.Add("数据库版本或可写状态异常");
        if (!Worker) risks.Add("后台任务心跳缺失或版本不符");
        if (!demo && !Replicas) risks.Add("主备未达到一主两备且至少一台同步");
        if (OpenGrants) risks.Add("离线授权尚未结清");
        if (Recalls) risks.Add("召回或隔离未结案");
        if (Issues) risks.Add("质检异常未复验");
        if (PrintFailures) risks.Add("打印异常未处理");
        if (ErpDifferences) risks.Add("ERP 差异未处理");
        if (Frozen) risks.Add("紧急冻结尚未解除");
        if (Paused) risks.Add("停线尚未审批复产");
        if (Downtime) risks.Add("设备停机尚未结束");
        if (Urgent) risks.Add("严重运维告警仍在触发");
        return risks.ToArray();
    }
}
