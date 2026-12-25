using Hegu.MES.Contracts;
using Hegu.MES.SharedKernel;

namespace Hegu.MES.Application.Tests;

public class IndustryTests
{
    static IndustryRequest Request(params string[] options) =>
        new(Guid.NewGuid(),"MAIN","保存",0,"计划配置",new("cosmetics","OEM","kg",options));

    [Fact]
    public void EnforceTemplateAndDeterministicOptionOrder()
    {
        Assert.Throws<Rule>(()=>IndustryConfiguration.Validate(Request("包材相容性")));
        Assert.Throws<Rule>(()=>IndustryConfiguration.Validate(Request("实验室管理","实验室管理")));
        Assert.Equal(new[]{"稳定性考察","实验室管理"},
            IndustryConfiguration.Validate(Request("实验室管理","稳定性考察"))!.Options);
    }

    [Theory]
    [InlineData("恢复")]
    [InlineData("退回")]
    [InlineData("发布")]
    public void ReviewNeverReplacesTheSubmittedProfile(string action)
        =>Assert.Throws<Rule>(()=>IndustryConfiguration.Validate(Request() with {Action=action}));
}
