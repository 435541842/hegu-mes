namespace Hegu.MES.Domain;

public sealed record ShiftAssessment(
    long Feeds, long Confirmed, long Pending, bool HandedOver, bool Matches,
    long Unreleased, long Calls, long Stops)
{
    public string[] Gaps()
    {
        List<string> issues = [];
        if (Feeds == 0) issues.Add("班内无投料记录");
        if (Confirmed == 0 || Pending != 0) issues.Add("无确认产量或仍有待确认报工");
        if (!HandedOver) issues.Add("尚未完成双人交接班");
        else if (!Matches) issues.Add("交班快照与当前报工不一致或当时仍有离线授权");
        if (Unreleased > 0) issues.Add("涉及未放行或召回的成品批次");
        if (Calls > 0) issues.Add("安灯尚未关闭");
        if (Stops > 0) issues.Add("停线尚未复产");
        return issues.ToArray();
    }
}
