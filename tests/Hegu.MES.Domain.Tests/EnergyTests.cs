namespace Hegu.MES.Domain.Tests;

public sealed class EnergyTests
{
    static readonly DateTime March=new(2024,3,1);
    static readonly EnergyTariff Flat=new(1,1,1,new string('平',24),1);
    static EnergyCycle Cycle(int m=3,EnergyTariff? tariff=null)=>new(new(2024,m,1),tariff??Flat,24,10,2);

    [Fact] public void SplitPartialPeakHour()
    {
        var e=Cycle(3,new(1,2,0.5m,"谷峰"+new string('平',22),1));
        e.Add(March.AddMinutes(45),0,March.AddMinutes(105),12);
        Assert.Equal(3,e.Valley);
        Assert.Equal(9,e.Peak);
        Assert.Equal(19.50m,e.Fee);
        Assert.Equal(1,e.Over);
        Assert.Equal(1,e.NightFlow);
        Assert.False(e.Full);
    }
    [Fact] public void CrossLeapDay()
    {
        var a=Cycle(2);
        var b=Cycle();
        foreach(var x in new[]{a,b})x.Add(March.AddMinutes(-20),30,March.AddMinutes(40),39);
        Assert.Equal(3,a.Days[28].Usage);
        Assert.Equal(6,b.Days[0].Usage);
        Assert.Equal(9,a.Usage+b.Usage);
    }
    [Fact] public void ExactHalfCentRoundOnce()
    {
        var e=Cycle();
        e.Add(March,0,March.AddDays(1),0.005m);
        Assert.Equal(0.01m,e.Fee);
        Assert.Equal(0,e.NightFlow);
    }
    [Fact] public void CompleteZeroAndMissingTariffAreDistinct()
    {
        var e=Cycle();
        var missing=new EnergyCycle(new(2024,3,1),null,24,0,0);
        for(var i=0;i<31;i++)
            foreach(var item in new[]{e,missing})item.Add(March.AddDays(i),0,March.AddDays(i+1),0);
        Assert.True(e.Ready);
        Assert.Equal(0,e.Fee);
        Assert.Null(missing.Fee);
        Assert.False(missing.Ready);
    }
    [Fact] public void DoNotPriceResetsOrGaps()
    {
        var e=Cycle();
        e.Add(March,5,March.AddHours(3),2);
        e.Add(March.AddHours(3),2,March.AddDays(2),34);
        Assert.Equal(1,e.Rollbacks);
        Assert.Equal(1,e.Gaps);
        Assert.Equal(0,e.Usage);
        Assert.False(e.Ready);
    }
}
