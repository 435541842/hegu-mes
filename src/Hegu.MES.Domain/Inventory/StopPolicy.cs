namespace Hegu.MES.Domain;

public sealed record StopPolicy(int Pending, int Unsettled, string Applicant)
{
    public static int Deadline(int? minutes) => minutes switch
    {
        null => 5,
        >= 1 and <= 30 => minutes.Value,
        _ => throw new Rule("签收时限须为 1 至 30 分钟")
    };

    public void CanRequest()
    {
        if (Pending != 0) throw new Rule("请先逐台签收，确认现场已停投", 409);
        if (Unsettled != 0) throw new Rule("请先核账并关闭受影响的离线授权", 409);
        if (Applicant != "") throw new Rule("已经申请解冻，请等待独立复核", 409);
    }

    public void CanReview(string actor)
    {
        if (Applicant == "" || Pending != 0 || Unsettled != 0)
            throw new Rule("现场冻结须完成签收、核账和解冻申请", 409);
        if (Applicant == actor) throw new Rule("申请人不能复核自己的解冻申请", 403);
    }
}
