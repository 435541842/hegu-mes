namespace Hegu.MES.Domain.Tests;

using Hegu.MES.SharedKernel;

public class GovernanceTests
{
    [Theory]
    [InlineData(2,7)]
    [InlineData(31,7)]
    [InlineData(3,6)]
    [InlineData(4,3651)]
    public void PolicyLimits(int n,int days)=>Assert.Throws<Rule>(()=>GovernancePolicy.Check(n,days));
    [Fact]
    public void ReviewRequiresEvidence()
    {
        GovernancePolicy.Check(30,3650);
        GovernancePolicy.Check(3,7);
        Assert.Throws<Rule>(()=>GovernancePolicy.Reason(" abc "));
        Assert.Throws<Rule>(()=>GovernancePolicy.Reason("123\n456"));
        Assert.Equal("审核通过",GovernancePolicy.Reason(" 审核通过 "));
        Assert.False(GovernancePolicy.FixedExporter("worker"));
        Assert.True(GovernancePolicy.FixedExporter("qc"));
    }
}
