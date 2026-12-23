namespace Hegu.MES.Domain;

public sealed record RolloutRisk(string Key,string Name,string Severity,string Advice);

// The monitoring layer must never mutate the production permit or resume a stopped line.
public sealed record RolloutObservation(bool Stopped,bool Calling,bool Quality,bool Recall,
    bool TerminalMissing,bool Offline,bool Expired,bool Running,bool Expiring)
{
    public IEnumerable<RolloutRisk> Evaluate(string status)
    {
        if(status=="已回退" || status=="观察暂停")
        {
            if(status=="观察暂停")
                yield return new("paused","观察暂停","关注","通知断网工位暂停，更新扩线批准并由另一人逐线复核");
            if(Offline)
                yield return new("settle","离线授权待核账","严重","核对实物与未同步流水，结清离线授权，保留原始凭据");
            if(status=="已回退" && Running)
                yield return new("running","回退后仍有在产工单","关注","核实现场停工、在制品隔离和工单交接");
        }
        if(status is not ("观察中" or "观察暂停" or "已验收" or "已回退")) yield break;
        if(Quality)
            yield return new("quality","质检异常未复验","严重","隔离影响批次并联系质检复验");
        if(Recall)
            yield return new("recall","批次隔离或召回","严重","核对召回处置范围及追溯记录");
        if(status=="已回退") yield break;
        if(Stopped)
            yield return new("stop","产线停线未恢复","严重","核对停线工单，按原流程申请复产和独立审批");
        if(Calling)
            yield return new("andon","安灯呼叫未关闭","关注","联系现场响应人处理并核对安灯结案");
        if(TerminalMissing)
            yield return new("station","无可用配对终端","严重","检查设备故障、终端配对和应急交接");
        if(Expired && status!="观察暂停")
            yield return new("expired","离线授权超期","关注","核对未同步流水和剩余授权，及时交账");
        if(Expiring && status=="观察中")
            yield return new("expiry","观察授权即将到期","关注","距换班或凭据到期不足十分钟，请核对成品批和交接安排");
    }
}
