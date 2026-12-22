using System.Text.Json.Nodes;
using Hegu.MES.Infrastructure;

namespace Hegu.MES.IntegrationTests;

public sealed class NoticeChannelTests
{
    const string Wx = """
        [{"factory":"MAIN","key":"duty","channel":"企业微信","url":"https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=sample"}]
        """;

    [Fact]
    public void DemoNeverEnablesProductionRoutes()
    {
        using var demo = new NoticeChannels("MAIN", true, false, Wx);
        Assert.Empty(demo.Routes);
        using var test = new NoticeChannels("MAIN", true, true, Wx);
        Assert.True(test.Invalid);
        Assert.Empty(test.Routes);
    }

    [Theory]
    [InlineData("MAIN","BRANCH")]
    [InlineData("https://","http://")]
    [InlineData("qyapi.weixin.qq.com","qyapi.weixin.qq.com.example.invalid")]
    [InlineData("?key=sample","?key=")]
    [InlineData("?key=sample","?key=sample&other=1")]
    [InlineData("duty","@admin")]
    public void InvalidRouteDisablesExternalList(string from,string to)
    {
        using var channels = new NoticeChannels("MAIN",false,false,Wx.Replace(from,to));
        Assert.True(channels.Invalid);
        Assert.Empty(channels.Routes);
    }

    [Fact]
    public async Task ChangedCredentialsDoNotRedirectExistingJobs()
    {
        using var before = new NoticeChannels("MAIN",false,false,Wx);
        using var after = new NoticeChannels("MAIN",false,false,Wx.Replace("sample","replacement"));
        var old = Assert.Single(before.Routes);
        var current = Assert.Single(after.Routes);
        Assert.NotEqual(old.Stamp,current.Stamp);
        Assert.DoesNotContain("sample",old.ToString());
        Assert.Equal("渠道缺失或已变更，请重新发布策略",await after.Send(
            new JsonObject { ["target"]=old.Key, ["stamp"]=old.Stamp }, CancellationToken.None));
    }
}
