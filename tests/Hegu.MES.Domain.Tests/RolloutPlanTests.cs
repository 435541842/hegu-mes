namespace Hegu.MES.Domain.Tests;

using Hegu.MES.SharedKernel;

public class RolloutPlanTests
{
    private static RolloutPlan Move(RolloutPlan plan,string action,int[] lines,string actor="planner",long approval=42,int wave=1)
        => plan.Advance(action,action=="建批"?0:wave,lines,1,actor,approval,Guid.NewGuid());

    private static RolloutPlan Proposed() => Move(RolloutPlan.Empty,"建批",[2,3]);
    private static RolloutPlan Approved() => Move(Proposed(),"审批",[2,3],"reviewer");

    [Fact]
    public void ProposalAndApprovalDoNotPermitProduction()
    {
        Assert.All(Approved().Rows,r=>Assert.False(r.Enabled));
        var opened=Move(Approved(),"放线",[3]);
        Assert.True(opened.Rows.Single(r=>r.Line==3).Enabled);
        Assert.False(opened.Rows.Single(r=>r.Line==2).Enabled);
        Assert.Throws<Rule>(()=>Move(opened,"建批",[4]));
    }

    [Theory]
    [InlineData("审批",403)]
    [InlineData("放线",409)]
    [InlineData("验收",409)]
    public void CannotSkipApproval(string op,int status)
    {
        Assert.Equal(status,Assert.Throws<Rule>(()=>Move(Proposed(),op,op=="审批"?[2,3]:[2])).Status);
    }

    [Fact]
    public void RejectsPilotDuplicateWrongWaveAndUnapprovedTargets()
    {
        foreach(var lines in new int[][]{[],[1],[2,2],[-1]})
            Assert.Throws<Rule>(()=>Move(RolloutPlan.Empty,"建批",lines));
        Assert.Throws<Rule>(()=>Move(Proposed(),"审批",[2],"other"));
        Assert.Throws<Rule>(()=>Move(Approved(),"放线",[4]));
        Assert.Throws<Rule>(()=>Move(Approved(),"放线",[2],wave:3));
        Assert.Throws<Rule>(()=>Move(Approved(),"放线",[2],approval:0));
        Assert.Throws<Rule>(()=>Move(Approved(),"放线",[2],approval:43));
    }

    [Fact]
    public void ExpiryPausesOnlyObservationAndRenewalRequiresIndependentRecovery()
    {
        var group=Move(Move(Approved(),"放线",[2]),"放线",[3]);
        var accepted=Move(group,"验收",[2],"other");
        foreach(long current in new long[]{0,43})
        {
            var stale=accepted.AtCredential(current);
            Assert.True(stale.Rows[0].Enabled);
            Assert.False(stale.Rows[1].Enabled);
            Assert.True(stale.Rows[1].Pending);
            Assert.Throws<Rule>(()=>Move(stale,"建批",[4],approval:43));
            Assert.Throws<Rule>(()=>Move(stale,"验收",[3],"other",current));
            Assert.Throws<Rule>(()=>Move(stale,"恢复",[3],"other",0));
            Assert.Throws<Rule>(()=>Move(stale,"恢复",[3],"other",42));
            Assert.Throws<Rule>(()=>Move(stale,"恢复",[3],"planner",43));
            var renewed=Move(stale,"恢复",[3],"other",43);
            Assert.True(renewed.Rows[1].Enabled);
            Assert.Equal(accepted.Rows[1].Opening,renewed.Rows[1].Opening);
            Assert.Equal(43,renewed.Rows[1].Admission);
            Assert.False(Move(stale,"回退",[3],approval:0).Rows[1].Enabled);
        }
    }

    [Fact]
    public void IndependentAcceptanceAndFreshBatchAfterRollback()
    {
        var both=Move(Move(Approved(),"放线",[2]),"放线",[3]);
        Assert.Throws<Rule>(()=>Move(both,"验收",[2]));
        var accepted=Move(both,"验收",[2],"other");
        var rolled=Move(accepted,"回退",[3],approval:0);
        Assert.True(rolled.Rows.Single(r=>r.Line==2).Enabled);
        Assert.False(rolled.Rows.Single(r=>r.Line==3).Enabled);
        Assert.Throws<Rule>(()=>Move(rolled,"放线",[3]));
        Assert.Throws<Rule>(()=>Move(rolled,"建批",[2]));
        var wave=Move(rolled,"建批",[3,4]);
        Assert.Equal(2,wave.Number);
        Assert.Throws<Rule>(()=>Move(wave,"放线",[3],wave:2));
        Assert.Throws<Rule>(()=>Move(wave,"整批回退",[2,3]));
        var undone=Move(wave,"整批回退",[2]);
        Assert.All(undone.Rows.Where(r=>r.Wave==2),r=>Assert.Equal("待审批",r.Status));
    }
}
