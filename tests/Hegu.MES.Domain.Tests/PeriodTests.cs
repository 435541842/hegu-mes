using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;

public sealed class PeriodTests
{
    [Fact] public void EndOfMonth()
    {
        var today=new DateOnly(2024,3,1);
        Assert.Equal(new DateOnly(2024,2,1),CostPeriod.Month("2024-02",today,true));
        Assert.Throws<Rule>(()=>CostPeriod.Month("2024-03",today,true));
        Assert.Throws<Rule>(()=>CostPeriod.Month("2024-04",today,false));
        Assert.Throws<Rule>(()=>CostPeriod.Month("2024-2",today,true));
    }
    [Fact] public void ExplicitAmounts()
    {
        CostPeriod.Pool("产量",0,0.01m,0,0);
        Assert.Throws<Rule>(()=>CostPeriod.Pool("工时",1,2,3,4));
        Assert.Throws<Rule>(()=>CostPeriod.Pool("生产时长",0,null,1,2));
        Assert.Throws<Rule>(()=>CostPeriod.Pool("产量",-1,1,1,2));
        Assert.Throws<Rule>(()=>CostPeriod.Pool("产量",0.001m,1,1,2));
    }
    [Fact] public void OnlyBalancedVouchers()
    {
        var lines=CostPeriod.Transfer(10,5,5,4,3,2,0,1);
        Assert.Equal(7,lines.Length);
        Assert.Equal(15,lines.Sum(l=>l.Debit));
        Assert.Equal(lines,CostPeriod.Reverse(CostPeriod.Reverse(lines)));
        Assert.Throws<Rule>(()=>CostPeriod.Transfer(10,5,5,4,3,2,0,0));
        Assert.Throws<Rule>(()=>CostPeriod.Transfer(0,0,0,0,0,0,0,0));
    }
}
