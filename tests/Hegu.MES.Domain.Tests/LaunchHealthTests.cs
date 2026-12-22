namespace Hegu.MES.Domain.Tests;

public class LaunchHealthTests
{
    [Fact]
    public void DemoOnlyRelaxesReplication()
    {
        var health = new LaunchHealth(true, true, true, false, false, false, false, false, false);
        Assert.Empty(health.Blockers(true));
        Assert.Single(health.Blockers(false));
        Assert.Empty((health with { Replicas = true }).Blockers(false));
        var blocked = new LaunchHealth(false, true, false, false, true, true, true, true, true);
        Assert.Equal(8, blocked.Blockers(false).Length);
        Assert.Equal(7, blocked.Blockers(true).Length);
        Assert.Single((health with { Writable = false }).Blockers(true));
    }
}
