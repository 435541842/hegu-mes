using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class IndustryProductionTests
{
    [Fact]
    public void FormulaUsesMassRatherThanPackageCount()
    {
        var targets=IndustryProduction.Scale([new("A","份",2,0.25m),new("B","桶",1,1.5m)],4);
        Assert.Equal(25m,targets[0].Percent);
        Assert.Equal(8m,targets[0].Quantity);
        Assert.Equal(8m,targets.Sum(x=>x.MassKg));
        Assert.Equal(100m,targets.Sum(x=>x.Percent));
        Assert.Throws<Rule>(()=>IndustryProduction.Scale([new("A","份",0.0001m,1)],1));
        Assert.Throws<Rule>(()=>IndustryProduction.Scale([new("A","份",1,0)],1));
    }

    [Fact]
    public void HouseholdCanUseShortRouteButCannotReportBeforeFilling()
    {
        ProcessStep Step(string name,string mode)=>new(name,"",mode,0,[new("检查","分",0,1,2)]);
        ProcessRoute route=new("试点",[Step("调配","投料"),Step("灌装","报工")]);
        IndustryProduction.Validate("household",route);
        Assert.Throws<Rule>(()=>IndustryProduction.Validate("cosmetics",route));
        Assert.Throws<Rule>(()=>IndustryProduction.Validate("household",new("试点",[Step("调配","投料与报工"),Step("灌装","报工")])));
        Assert.Throws<Rule>(()=>IndustryProduction.Validate("household",new("试点",[Step("调配","投料"),Step("灌装","投料与报工")])));
    }

    [Theory]
    [InlineData("release")]
    [InlineData("ship")]
    [InlineData("wmsPick")]
    [InlineData("wmsTask")]
    public void ShipmentRequiresBothCurrentApprovals(string action)
    {
        var good=new IndustryProgress(true,true,"终审通过","终审通过");
        good.Guard(action,false);
        foreach(var state in new[]{"","模拟放行","隔离","待终审","已拒绝"})
        {
            Assert.Throws<Rule>(()=>(good with {Bulk=state}).Guard(action,false));
            Assert.Throws<Rule>(()=>(good with {Final=state}).Guard(action,false));
        }
    }

    [Fact]
    public void ATrackingFailureNeedsNewReviewAndDecision()
    {
        var now=DateTimeOffset.UtcNow;
        LabPoint p=new("感官","目检","测试","",null,null,"符合",0,true);
        LabProtocol protocol=new("试点",1,[p,p with {Category="稳定性",Blocking=false}]);
        var state=LabProgress.New;
        void Move(string action,string actor,int point=0,string value="",string evidence="")=>
            state=state.Move(protocol,action,point,value,evidence,actor,actor=="A",now,now,true);
        Move("检验","A",1,"符合","1");
        Move("复核","B");
        Assert.Throws<Rule>(()=>Move("模拟放行","C"));
        Move("终审通过","C");
        Move("检验","A",2,"异常","2");
        Assert.Equal("隔离",state.Phase);
        Move("复测","A",2,"符合","3");
        Assert.Equal("待复核",state.Phase);
        Assert.Throws<Rule>(()=>Move("终审通过","C"));
        Move("复核","B");
        Move("终审通过","C");
        Assert.Equal("终审通过",state.Phase);
    }
}
