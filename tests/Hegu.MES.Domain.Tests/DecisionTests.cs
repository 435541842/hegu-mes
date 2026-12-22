using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;
public sealed class DecisionTests
{
    [Fact] public void ValidationWeekHeldOut()
    {
        var normal=WeeklyForecast.Fit([10,20,30,40,50,60,70,80]);
        var shock=WeeklyForecast.Fit([10,20,30,40,50,60,70,999]);
        Assert.Equal(normal.Alpha,shock.Alpha);
        Assert.Equal(1m,normal.Alpha);
        Assert.Equal(10m,normal.LastError);
        Assert.Equal(929m,shock.LastError);
        Assert.Equal(80m,normal.Estimate);
    }
    [Fact] public void MissingDataNotZero()
    {
        Assert.Null(WeeklyForecast.Fit([0,0,0,0,1,1,1,1]).Estimate);
        Assert.Null(WeeklyForecast.Fit([2,2,2,-1,2,2]).Estimate);
        Assert.Null(WeeklyForecast.Fit([1,0,0,0,1,0,0,0]).Estimate);
        Assert.Equal(2m,WeeklyForecast.Fit([2,2,2,2,2]).Estimate);
    }
    [Fact] public void RobustLowOutput()
    {
        long[] x=[100,100,100,100,5000,0];
        Assert.Null(OutputSignal.Detect([100,100],10));
        Assert.True(OutputSignal.Detect(x,40)!.Low);
        Assert.False(OutputSignal.Detect(x,80)!.Low);
        Assert.False(OutputSignal.Detect(x,0)!.Low);
    }
    [Theory]
    [InlineData("最近14天第2条线产量", "production",14,2)]
    [InlineData("1号线昨天质检", "quality",1,1)]
    [InlineData("未来7天物料短缺", "stock",7,0)]
    [InlineData("近 7 天 1 号线产量如何", "production",7,1)]
    [InlineData("最近两周一号线质检", "quality",14,1)]
    [InlineData("设备故障风险", "equipment",7,0)]
    [InlineData("今日成本超支", "cost",1,0)]
    [InlineData("经营日报", "report",1,0)]
    public void Query(string q,string topic,int days,int line)
    {
        var result=DecisionIntent.Parse(q,7,0);
        Assert.Equal(topic,result.Topic);
        Assert.Equal(days,result.Days);
        Assert.Equal(line,result.Line);
    }
    [Theory]
    [InlineData("未来30天物料预测")]
    [InlineData("全厂1号线产量")]
    [InlineData("drop table lots")]
    [InlineData("库存调拨")]
    [InlineData("近90天产量")]
    [InlineData("1号线和2号线产量")]
    public void Reject(string q)=>Assert.Throws<Rule>(()=>DecisionIntent.Parse(q,7,0));
}

