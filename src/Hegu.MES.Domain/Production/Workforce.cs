namespace Hegu.MES.Domain;

public record Attendance(DateTime? Arrival,DateTime? Departure,int BreakMinutes)
{
    public int Minutes(string status,DateTime start,DateTime end,DateTime now)
    {
        if(status is "请假" or "缺勤")
        {
            if(Arrival!=null||Departure!=null||BreakMinutes!=0)throw new Rule("请假或缺勤不能同时登记工时");
            if(status=="缺勤" && now<end)throw new Rule("班次结束后才能登记缺勤");
            return 0;
        }
        if(status!="出勤" || Arrival==null || Departure==null || Arrival<start || Departure>end ||
           Departure>now || Departure<=Arrival || BreakMinutes<0)
            throw new Rule("请核对班次范围及实际到离时间，不能预填未来工时");
        var minutes=(int)(Departure.Value-Arrival.Value).TotalMinutes-BreakMinutes;
        if(minutes<=0)throw new Rule("扣除休息后工时必须为正");
        return minutes;
    }
}

public record PayInput(string Employee,string Name,string Department,DateOnly Day,string Shift,int Line,
    string Team,string Station,string Status,int Minutes,int Revision,string? Mode,decimal? Hourly,decimal? Piece,
    int? RateVersion,long Boxes,long Pending,bool Ended);
public record Wage(PayInput Work,decimal Share,decimal TimePay,decimal PiecePay,string? Issue)
{
    public decimal Total=>TimePay+PiecePay;
}
public static class Wages
{
    public static void Validate(string mode,decimal? hourly,decimal? piece)
    {
        if(hourly is null or <0 or >1000000 || piece is null or <0 or >1000000 ||
           decimal.Round(hourly.Value,2)!=hourly || decimal.Round(piece.Value,4)!=piece ||
           !(mode=="计时" && hourly>0 && piece==0 || mode=="计件" && piece>0 && hourly==0 ||
             mode=="计时加计件" && piece>0 && hourly>0))
            throw new Rule("请按计薪方式填入单价，时薪最多两位小数、计件最多四位，未使用项填零");
    }
    static decimal Money(decimal amount)=>decimal.Round(amount,2,MidpointRounding.AwayFromZero);
    public static Wage[] Calculate(PayInput[] work)
    {
        var result=new List<Wage>();
        foreach(var group in work.GroupBy(r=>(r.Day,r.Shift,r.Line)))
        {
            var pieceMinutes=group.Where(r=>r.Piece>0).Sum(r=>(long)r.Minutes);
            foreach(var w in group)
            {
                string? issue=!w.Ended?"班次未结束":w.Status=="排班"?"待补考勤":
                    w.Pending>0?"存在待确认报工":w.Minutes>0 && w.Mode==null?"缺少有效单价":null;
                var share=w.Piece>0 && pieceMinutes>0 ? (decimal)w.Boxes*w.Minutes/pieceMinutes:0;
                result.Add(new(w,decimal.Round(share,6),Money((w.Hourly??0)*w.Minutes/60m),
                    Money((w.Piece??0)*share),issue));
            }
        }
        return result.ToArray();
    }
}
