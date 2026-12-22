using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;

public class BatchReviewTests
{
    readonly BatchReview draft=new(0,0,"未提交","","","");
    readonly BatchReview submitted=new(1,1,"待质审","a","","snapshot");
    readonly BatchReview reviewed=new(1,2,"待终审","a","b","snapshot");
    [Fact] public void EnforceEvidence()
    {
        Assert.Throws<Rule>(()=>draft.Advance("submit","a","snapshot",false));
        Assert.Equal("待质审",draft.Advance("submit","a","snapshot",true));
        Assert.Throws<Rule>(()=>submitted.Advance("review","b","changed",true));
        Assert.Equal("退回",submitted.Advance("reject","b","changed",false));
        Assert.Throws<Rule>(()=>reviewed.Advance("archive","c","snapshot",false));
    }
    [Fact] public void RequireIndependentSigners()
    {
        Assert.Throws<Rule>(()=>submitted.Advance("review","a","snapshot",true));
        Assert.Throws<Rule>(()=>submitted.Advance("archive","c","snapshot",true));
        Assert.Equal("待终审",submitted.Advance("review","b","snapshot",true));
        Assert.Throws<Rule>(()=>reviewed.Advance("archive","b","snapshot",true));
        Assert.Throws<Rule>(()=>reviewed.Advance("archive","a","snapshot",true));
        Assert.Equal("已归档",reviewed.Advance("archive","c","snapshot",true));
    }
    [Fact] public void SupplementRequiresNewEvidence()
    {
        var final=reviewed with {State="已归档",Step=3};
        Assert.Throws<Rule>(()=>final.Advance("submit","a","snapshot",true));
        Assert.Equal("待质审",final.Advance("submit","a","changed",true));
    }
    [Fact] public void ValidateEnvironment()
    {
        BatchReview.Observation("投料口",-5.2m,100);
        Assert.Throws<Rule>(()=>BatchReview.Observation(" ",5,10));
        Assert.Throws<Rule>(()=>BatchReview.Observation("A",5,101));
        Assert.Throws<Rule>(()=>BatchReview.Observation("A",null,1));
        Assert.Throws<Rule>(()=>BatchReview.Observation("A",5.777m,1));
    }
}
