namespace Hegu.MES.Domain.Tests;

using Hegu.MES.SharedKernel;

public sealed class WorkspaceTests
{
    [Theory]
    [InlineData("viewer","workflow",false)]
    [InlineData("admin","security",true)]
    [InlineData("warehouse","payroll",false)]
    [InlineData("operator","equipment",true)]
    [InlineData("admin","unknown",false)]
    public void FixedMenu(string role,string key,bool expected)
        => Assert.Equal(expected, WorkspaceMenu.Visible(key,role,null,DateTimeOffset.UtcNow));

    [Fact] public void ExpiredRoleCannotSupplyPins()
    {
        var time=DateTimeOffset.UtcNow;
        var access=new AccessProfile([],[],false,false,"","",[new RoleGrant("test","worker",[],["feed"],time)]);
        Assert.True(WorkspaceMenu.Visible("feed","custom",access,time.AddSeconds(-1)));
        Assert.False(WorkspaceMenu.Visible("feed","custom",access,time));
    }
    [Fact] public void RejectsMalformedSettings()
    {
        foreach (string[]? pins in new string[]?[]{null,[""],["qc","qc"],Enumerable.Range(1,9).Select(x=>x.ToString()).ToArray()})
            Assert.Throws<Rule>(()=>WorkspaceMenu.Check(pins,"standard",_=>true));
        Assert.Throws<Rule>(()=>WorkspaceMenu.Check([],"free",_=>true));
        Assert.Equal(403,Assert.Throws<Rule>(()=>WorkspaceMenu.Check(["erp"],"compact",_=>false)).Status);
    }
}
