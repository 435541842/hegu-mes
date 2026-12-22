using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;

public class InstructionTests
{
    [Fact] public void AuthorMayNotApprove()
    {
        Assert.Equal("待审",InstructionRun.Review("submit","草稿","a","a"));
        Assert.Throws<Rule>(()=>InstructionRun.Review("approve","待审","a","a"));
        Assert.Throws<Rule>(()=>InstructionRun.Review("approve","草稿","a","b"));
    }
    [Fact] public void NoSkippingOrSelfReview()
    {
        var run=new InstructionRun("",0,0).Advance("sign",0,0,2,true,"a","a");
        Assert.Throws<Rule>(()=>run.Advance("check",1,2,2,true,"a","a"));
        var end=run.Advance("check",1,1,2,true,"a","a").Advance("check",2,2,2,true,"a","a");
        Assert.Equal("待首件",end.State);
        Assert.Throws<Rule>(()=>end.Advance("pass",3,0,2,true,"a","a"));
        Assert.Equal("完成",end.Advance("pass",3,0,2,true,"b","a").State);
        var again=end.Advance("fail",3,0,2,true,"b","a");
        Assert.Equal(0,again.Advance("sign",4,0,2,true,"a","a").Step);
    }
    [Fact] public void InvalidInputs()
    {
        Assert.Throws<Rule>(()=>InstructionRun.Validate("投料","书",[" "]));
        Assert.Throws<Rule>(()=>InstructionRun.Media("text/html",new byte[20]));
        Assert.Throws<Rule>(()=>InstructionRun.Media("image/jpeg",new byte[20]));
    }
}
