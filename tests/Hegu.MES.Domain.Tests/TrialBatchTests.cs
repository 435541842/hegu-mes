namespace Hegu.MES.Domain.Tests;

public class TrialBatchTests
{
    private static readonly TrialBatch Complete = new(true, true, false, 2, 10, 10, 0);

    [Fact]
    public void ReleasedAndReconciledBatchCanBeReviewed() => Assert.Empty(Complete.Gaps());

    [Theory]
    [InlineData(false, true, false, 2, 10, 10, 0)]
    [InlineData(true, false, false, 2, 10, 10, 0)]
    [InlineData(true, true, true, 2, 10, 10, 0)]
    [InlineData(true, true, false, 0, 10, 10, 0)]
    [InlineData(true, true, false, 2, 0, 0, 0)]
    [InlineData(true, true, false, 2, 10, 9, 0)]
    [InlineData(true, true, false, 2, 10, 10, 1)]
    public void AnyGapBlocksReview(bool released, bool inspected, bool recalled,
        long feeds, long units, long confirmed, long pending)
    {
        var batch = new TrialBatch(released, inspected, recalled, feeds, units, confirmed, pending);
        Assert.Single(batch.Gaps());
    }
}
