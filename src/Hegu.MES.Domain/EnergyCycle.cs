namespace Hegu.MES.Domain;

public record EnergyTariff(decimal Normal,decimal Peak,decimal Valley,string Hours,int Revision);
public sealed class EnergyDay
{
    public decimal Peak { get; internal set; }
    public decimal Normal { get; internal set; }
    public decimal Valley { get; internal set; }
    public decimal Usage=>Peak+Normal+Valley;
    public decimal Charge { get; internal set; }
    public long Seconds=>Ticks/TimeSpan.TicksPerSecond;
    internal long Ticks;
}

// Shanghai wall clock for post-2000 periods. Never extrapolate beyond either measured endpoint.
public sealed class EnergyCycle(DateOnly month,EnergyTariff? tariff,int gap,decimal high,decimal night)
{
    readonly DateTime start=month.ToDateTime(TimeOnly.MinValue);
    readonly DateTime end=month.AddMonths(1).ToDateTime(TimeOnly.MinValue);
    public EnergyDay[] Days { get; }=Enumerable.Range(1,DateTime.DaysInMonth(month.Year,month.Month)).Select(_=>new EnergyDay()).ToArray();
    public int Rollbacks {get;private set;}
    public int Gaps {get;private set;}
    public int Faults {get;private set;}
    public int Over {get;private set;}
    public int NightFlow {get;private set;}
    public decimal MaxRate {get;private set;}
    public decimal Peak=>Days.Sum(d=>d.Peak);
    public decimal Normal=>Days.Sum(d=>d.Normal);
    public decimal Valley=>Days.Sum(d=>d.Valley);
    public decimal Usage=>decimal.Round(Peak+Normal+Valley,6);
    public decimal? Fee=>tariff==null?null:decimal.Round(Days.Sum(d=>d.Charge),2,MidpointRounding.AwayFromZero);
    public bool Full=>Days.Sum(d=>d.Ticks)==(end-start).Ticks;
    public bool Ready=>Full && Fee!=null && Rollbacks==0 && Gaps==0;
    public bool Priced=>tariff!=null;

    public void Fault(DateTime at)
    {
        if(at>=start && at<end)Faults++;
    }
    public void Add(DateTime a,decimal first,DateTime b,decimal last)
    {
        if(a>=end || b<=start)return;
        var ticks=(b-a).Ticks;
        if(ticks<=0)throw new Rule("采样必须按时间递增");
        if(last<first){Rollbacks++;return;}
        if(ticks>gap*TimeSpan.TicksPerHour){Gaps++;return;}
        var rate=(last-first)*TimeSpan.TicksPerHour/ticks;
        MaxRate=Math.Max(rate,MaxRate);
        if(high>0 && rate>high)Over++;
        // Flag only intervals measured entirely during quiet hours, never inferred from a daily total.
        if(night>0 && rate>night && a>=start && b<=end && b<=a.Date.AddHours(5))NightFlow++;
        var cursor=a<start?start:a;
        var stop=b>end?end:b;
        while(cursor<stop)
        {
            var next=cursor.Date.AddHours(cursor.Hour+1);
            if(next>stop)next=stop;
            var span=(next-cursor).Ticks;
            // Subtract cumulative quantities so recurring fractions cannot lose a cent at a half-cent tie.
            decimal To(DateTime t)=>(last-first)*(t-a).Ticks/ticks;
            var amount=To(next)-To(cursor);
            var day=Days[cursor.Day-1];
            day.Ticks+=span;
            switch(tariff?.Hours[cursor.Hour])
            {
                case '峰': day.Peak+=amount;day.Charge+=amount*tariff!.Peak;break;
                case '谷': day.Valley+=amount;day.Charge+=amount*tariff!.Valley;break;
                default: day.Normal+=amount;day.Charge+=amount*(tariff?.Normal??0);break;
            }
            cursor=next;
        }
    }
}
