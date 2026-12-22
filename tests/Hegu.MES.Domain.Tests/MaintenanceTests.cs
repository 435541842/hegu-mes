using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;

public class MaintenanceTests
{
    [Fact] public void RequireEveryCheckAndEscalateAnyFailure()
    {
        Maintenance.Verify("清洁|紧固",["正常","异常"],"异常");
        Maintenance.Verify("",null,"正常");
        Assert.Throws<Rule>(()=>Maintenance.Verify("清洁|紧固",["正常"],"正常"));
        Assert.Throws<Rule>(()=>Maintenance.Verify("清洁",["异常"],"正常"));
        Assert.Throws<Rule>(()=>Maintenance.Verify("清洁",["正常"],"异常"));
    }
    [Theory]
    [InlineData("检查|检查")]
    [InlineData("检查|")]
    [InlineData(" 注油")]
    public void InvalidList(string tasks)=>Assert.Throws<Rule>(()=>Maintenance.Tasks(tasks));

    [Fact] public void DoNotRoundOrAssumeMissingCosts()
    {
        Maintenance.Job("repairFinish",null,null,null,90,42.12m,0);
        Assert.Throws<Rule>(()=>Maintenance.Job("repairFinish",null,null,null,90,null,1));
        Assert.Throws<Rule>(()=>Maintenance.CheckMoney(-1));
        Assert.Throws<Rule>(()=>Maintenance.CheckMoney(1.001m));
    }
    [Fact] public void OnlyNewJobCanReferenceCurrentAndon()
    {
        Maintenance.Job("repairOpen",4,8,"紧急",null,null,null);
        Assert.Throws<Rule>(()=>Maintenance.Job("repairOpen",4,null,null,null,null,null));
        Assert.Throws<Rule>(()=>Maintenance.Job("repairAccept",4,8,null,null,null,null));
    }
}
