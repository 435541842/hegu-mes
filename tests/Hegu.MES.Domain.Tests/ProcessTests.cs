using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class ProcessTests
{
    static ProcessStep Example => new("混合","D01","投料与报工",30,[new("温度","℃",-1,0,1)]);

    [Fact]
    public void DesignValidatesReachabilityEquipmentAndLimits()
    {
        void Validate(params ProcessStep[] steps)=>new ProcessRoute("示例",steps).Validate(["D01"]);
        Validate(Example);
        Assert.Throws<Rule>(()=>Validate(Example,Example));
        Assert.Throws<Rule>(()=>Validate(Example with{Device="D02"}));
        Assert.Throws<Rule>(()=>Validate(Example with{Mode="投料"}));
        Assert.Throws<Rule>(()=>Validate(Example with{Limits=[new("转速","rpm",100,50,150)]}));
    }

    [Theory]
    [InlineData("-1",true)]
    [InlineData("1",true)]
    [InlineData("1.000001",false)]
    [InlineData("-1.000001",false)]
    public void InclusiveDecimalRange(string input,bool passed)=>
        Assert.Equal(passed,ProcessRoute.Evaluate(Example,[input]).Single().Passed);

    [Theory]
    [InlineData("1e0")]
    [InlineData("0.0000001")]
    [InlineData("")]
    public void RejectMalformedReadings(string input)=>Assert.Throws<Rule>(()=>ProcessRoute.Evaluate(Example,[input]));

    [Fact]
    public void RetestCannotSkipReviewOrReconciliation()
    {
        var p=new ProcessProgress(1,"执行中");
        void Move(string action,bool pass=true,bool independent=true,bool outstanding=false,bool elapsed=true)=>
            p=p.Next(action,pass,independent,outstanding,elapsed,2);
        Move("记录",false);
        Assert.Throws<Rule>(()=>Move("复核"));
        Move("记录");Move("记录");
        Assert.Throws<Rule>(()=>Move("完成"));
        Assert.Throws<Rule>(()=>Move("复核",independent:false));
        Move("退回");Move("记录");Move("复核");
        Assert.Throws<Rule>(()=>Move("完成",outstanding:true));
        Assert.Throws<Rule>(()=>Move("完成",elapsed:false));
        Move("完成");
        Assert.Equal(new ProcessProgress(2,"待开始"),p);
        Assert.Throws<Rule>(()=>Move("记录"));
        Move("开始");Move("记录");Move("完成");
        Assert.Throws<Rule>(()=>Move("开始"));
    }

    [Fact]
    public void BlockedStepAllowsAccountingOnly()
    {
        var p=new ProcessProgress(1,"超限");
        foreach(var action in new[]{"sync","settle","reconcile","report"})p.Guard(action,Example.Mode,true);
        foreach(var action in new[]{"feed","report","confirm","reserve","close","pack","split","label","stageWip","release"})
            Assert.Throws<Rule>(()=>p.Guard(action,Example.Mode,false));
        Assert.Throws<Rule>(()=>new ProcessProgress(1,"合格").Guard("reserve","投料",false));
    }
}
