namespace Hegu.MES.Domain.Tests;

public sealed class ConsistencyTests
{
    static readonly DateTimeOffset Start = new(2026, 12, 18, 19, 55, 0, TimeSpan.FromHours(8));
    static readonly OfflineReservation Grant = new("g", "u", "device", 1, false, new(Start, Start.AddMinutes(30)));

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(599999, false)]
    [InlineData(600000, true)]
    [InlineData(600001, true)]
    public void StrictLimitUsesTheOriginalBoundaryAcrossShifts(int millis, bool review)
    {
        var cutoff = Start.AddMinutes(10);
        Assert.Equal(review, Grant.NeedsReview(Start.AddMilliseconds(millis), cutoff.ToUniversalTime(), Start.AddHours(1)));
    }

    [Fact]
    public void UnknownOrOutOfWindowTimesRequireReview()
    {
        var late = Start.AddHours(1);
        Assert.True(Grant.NeedsReview(null, late, late));
        Assert.True(Grant.NeedsReview(Start, null, late));
        Assert.True(Grant.NeedsReview(Start.AddSeconds(6), late, Start));
        Assert.True(Grant.NeedsReview(Start.AddMinutes(30), late, late));
    }
}
