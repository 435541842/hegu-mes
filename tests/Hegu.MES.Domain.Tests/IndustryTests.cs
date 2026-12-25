namespace Hegu.MES.Domain.Tests;

using Hegu.MES.SharedKernel;

public class IndustryTests
{
    [Theory]
    [InlineData("food","箱","半成品追溯")]
    [InlineData("cosmetics","支","稳定性考察")]
    [InlineData("household","桶","包材相容性")]
    public void PreviewDoesNotChangeProduction(string code,string unit,string option)
    {
        var plan=IndustryCatalog.Resolve(new(code,"ODM",unit,[option]));
        Assert.Contains(option,plan.Modules);
        Assert.Contains("客户配方保密",plan.Modules);
        Assert.NotEmpty(plan.Pending);
        Assert.Equal("food",IndustryCatalog.Production.Code);
        Assert.Equal(new[]{"清场","首袋喷码","巡检","终检"},IndustryCatalog.Production.Checks.ToArray());
        Assert.Equal(new[]{"清场","巡检","终检"},IndustryCatalog.Production.IntermediateChecks.ToArray());
    }

    [Theory]
    [InlineData("other","箱","自主生产")]
    [InlineData("food","kg","自主生产")]
    [InlineData("cosmetics","kg","unknown")]
    public void RejectUnknownTemplatesUnitsOrModes(string code,string unit,string mode)
        =>Assert.Throws<Rule>(()=>IndustryCatalog.Resolve(new(code,mode,unit,[])));

    [Theory]
    [InlineData("发布","owner",1,403)]
    [InlineData("退回","owner",1,403)]
    [InlineData("撤销","peer",1,403)]
    [InlineData("发布","peer",0,409)]
    [InlineData("保存","owner",1,409)]
    [InlineData("恢复","peer",1,409)]
    public void OnlyAnotherReviewerCanPublishTheCurrentSubmission(string action,string actor,int revision,int status)
    {
        var state=new IndustryChange(1,"保存","owner");
        Assert.Equal(status,Assert.Throws<Rule>(()=>state.Validate(actor,action,revision,0)).Status);
    }
}
