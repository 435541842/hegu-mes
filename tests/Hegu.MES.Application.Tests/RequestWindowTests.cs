namespace Hegu.MES.Application.Tests;

public class RequestWindowTests
{
    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void BoundariesAndPrivacy()
    {
        var clock = new Clock();
        var window = new RequestWindow(clock);
        for (int i = 1; i <= 20; i++) window.Observe("GET /a", i == 2 ? 403 : 200, i * 50, i.ToString());
        var view = window.Snapshot();
        Assert.Equal(new RequestWindow.Summary(20, 950, 0, 1, 1), view.Total);
        Assert.Equal(new[] { "20", "2" }, view.Incidents.Select(x => x.Trace));
        clock.Now = clock.Now.AddMinutes(9);
        window.Observe("POST /b", 503, 1, "failure");
        view = window.Snapshot();
        Assert.Equal("POST /b", view.Routes[0].Route);
        Assert.Equal(1, view.Trend.Last().Errors);
        Assert.Equal(21, view.Trend.Sum(s => s.Count));
        clock.Now = clock.Now.AddMinutes(1);
        Assert.Single(window.Snapshot().Incidents);
        clock.Now = clock.Now.AddMinutes(9);
        Assert.Empty(window.Snapshot().Routes);
    }

    [Fact]
    public void ConcurrencyAndRetention()
    {
        var clock = new Clock();
        var window = new RequestWindow(clock);
        Parallel.For(0, 2 * RequestWindow.Capacity, n => window.Observe("GET /a", 500, 10, n.ToString()));
        var view = window.Snapshot();
        Assert.True(view.Truncated);
        Assert.Equal(RequestWindow.Capacity, view.Total.Errors);
        Assert.Equal(30, view.Incidents.Length);
        clock.Now = clock.Now.AddMinutes(11);
        Assert.False(window.Snapshot().Truncated);
    }
}
