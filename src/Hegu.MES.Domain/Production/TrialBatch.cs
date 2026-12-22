namespace Hegu.MES.Domain;

public sealed record TrialBatch(bool Released, bool Inspected, bool Recalled,
    long Feeds, long Units, long Confirmed, long Pending)
{
    public string[] Gaps()
    {
        List<string> reasons=[];
        if(Feeds<=0)reasons.Add("尚无投料");
        if(Units<=0 || Confirmed!=Units || Pending!=0)reasons.Add("报工待确认或数量不符");
        if(!Inspected)reasons.Add("终检未通过");
        if(!Released)reasons.Add("成品批次未放行");
        if(Recalled)reasons.Add("批次隔离或召回");
        return reasons.ToArray();
    }
}
