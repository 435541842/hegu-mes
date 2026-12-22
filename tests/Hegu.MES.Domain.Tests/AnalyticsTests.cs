namespace Hegu.MES.Domain.Tests;
using Hegu.MES.SharedKernel;

public class AnalyticsTests
{
    [Theory]
    [InlineData("month","2024-03-01T00:00:00Z","2024-02-01","2024-02-29","2024-04-01T00:00:00Z")]
    [InlineData("week","2024-01-01T00:00:00Z","2023-12-25","2023-12-31","2024-01-08T00:00:00Z")]
    [InlineData("day","2024-01-01T00:00:00Z","2023-12-31","2023-12-31","2024-01-02T00:00:00Z")]
    public void ClosedPeriod(string kind,string at,string from,string to,string next)
    {
        var due=DateTimeOffset.Parse(at);
        Assert.Equal(due,AnalyticsPolicy.Next(kind,8,due.AddSeconds(-1)));
        Assert.Equal(DateTimeOffset.Parse(next),AnalyticsPolicy.Next(kind,8,due));
        Assert.Equal((DateOnly.Parse(from),DateOnly.Parse(to)),AnalyticsPolicy.Period(kind,due));
    }
    [Fact]
    public void LocalMidnight()
    {
        var due=DateTimeOffset.Parse("2025-01-31T16:00:00Z");
        Assert.Equal(due,AnalyticsPolicy.Next("month",0,due.AddSeconds(-1)));
        Assert.Equal(new DateOnly(2025,1,31),AnalyticsPolicy.Period("month",due).To);
        Assert.Null(AnalyticsPolicy.Next("",0,due));
    }
    [Theory]
    [InlineData("place","place","sum","day",8)]
    [InlineData("invalid","","count","day",8)]
    [InlineData("day","","avg","year",8)]
    [InlineData("day","","avg","day",24)]
    [InlineData("day","","invalid","day",8)]
    public void RejectInvalidDesign(string x,string y,string metric,string cycle,int hour)=>
        Assert.Throws<Rule>(()=>AnalyticsPolicy.Validate("报表",x,y,metric,"bar",cycle,hour));
}
