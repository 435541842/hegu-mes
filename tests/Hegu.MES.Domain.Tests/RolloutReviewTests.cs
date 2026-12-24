namespace Hegu.MES.Domain.Tests;

public class RolloutReviewTests
{
    [Theory]
    [InlineData(1,1,1,1,1,1,"严重风险")]
    [InlineData(1,0,1,1,1,1,"未恢复")]
    [InlineData(0,0,1,1,1,1,"结案后复发")]
    [InlineData(0,0,1,0,1,1,"同单")]
    [InlineData(0,0,1,0,0,1,"独立复核")]
    [InlineData(0,0,0,0,0,1,"人工响应")]
    [InlineData(0,0,0,0,0,0,"继续观察")]
    public void ReviewPrioritisesLiveRiskThenRecurrence(int active,int critical,int pending,int reopened,int repeated,int missing,string focus)
    {
        Assert.Contains(focus,new RolloutReview(active,critical,pending,reopened,repeated,missing).Advice);
    }
}
