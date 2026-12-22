using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class AccessRules
{
    static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    static RoleGrant Supervisor(DateTimeOffset? until) =>
        new("主管", "leader", ["undoFeed", "confirm"], ["feed"], until);

    [Fact]
    public void AllTemplatesRespectExistingBusinessRules()
    {
        foreach (var role in new[] { "warehouse", "leader", "worker", "operator", "qc", "viewer", "buyer", "data", "rd", "hr" })
            AccessPolicy.Validate(role, AccessPolicy.Menus.Keys.ToArray(),
                AccessPolicy.Rules.Where(x => x.Roles.Contains(role)).Select(x => x.Code).ToArray());
    }

    [Theory]
    [InlineData("admin", "orders", "order")]
    [InlineData("worker", "feed", "reserve")]
    [InlineData("leader", "feed", "order")]
    [InlineData("leader", "qc", "release")]
    [InlineData("qc", "qc", "configure")]
    public void InvalidRolesAreRejected(string template, string menu, string command) =>
        Assert.Throws<Rule>(() => AccessPolicy.Validate(template, [menu], [command]));

    [Fact]
    public void ScopeExpiresAtTheBoundary()
    {
        var profile = new AccessProfile([1], [], true, true, "生产", "主管", [Supervisor(Now)]);
        Assert.Throws<Rule>(() => profile.Authorize("confirm", Now));
        Assert.Equal("leader", profile.Authorize("confirm", Now.AddSeconds(-1)).Template);
    }

    [Fact]
    public void PermanentGrantTakesPriority()
    {
        var profile = new AccessProfile([1], [], true, true, "生产", "主管", [Supervisor(Now.AddHours(1)), Supervisor(null)]);
        Assert.Null(profile.Authorize("confirm", Now).Until);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void EmergencyNeedsPostAndPersonalGrant(bool emergency, bool supervisor)
    {
        var profile = new AccessProfile([1], [], emergency, supervisor, "生产", "主管", [Supervisor(null)]);
        Assert.Throws<Rule>(() => profile.Authorize("undoFeed", Now));
    }
}
