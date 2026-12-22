using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class NotifyPolicyTests
{
    const string Template = "{工厂} {级别} {单号} {标题} {动作} {阶段} {状态} {时间}";

    [Fact]
    public void DeadlinesAreAbsoluteAndStrictlyIncreasing()
    {
        NotifyPolicy.Validate(Template,[0,1,1440]);
        foreach(var invalid in new int[][]{[],[10],[0,0],[0,3,2],[0,10,1441],[0,1,2,3]})
            Assert.Throws<Rule>(()=>NotifyPolicy.Validate(Template,invalid));
    }

    [Theory]
    [InlineData("{单号}{标题}{标{工厂}题}")]
    [InlineData("{单号}")]
    [InlineData("{标题}")]
    [InlineData("{标题} {单号} {密码}")]
    [InlineData("{标题} {单号}\r\n")]
    public void RejectUnsupportedTemplateFields(string template) =>
        Assert.Throws<Rule>(()=>NotifyPolicy.Validate(template,[0]));

    [Fact]
    public void BackoffEndsAfterThirdAttempt()
    {
        Assert.Equal(30,NotifyPolicy.RetrySeconds(1));
        Assert.Equal(120,NotifyPolicy.RetrySeconds(2));
        Assert.Equal(0,NotifyPolicy.RetrySeconds(3));
        Assert.Equal(0,NotifyPolicy.RetrySeconds(4));
    }
}
