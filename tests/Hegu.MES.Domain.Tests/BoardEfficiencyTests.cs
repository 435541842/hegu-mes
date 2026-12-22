namespace Hegu.MES.Domain.Tests;

public class BoardEfficiencyTests
{
    [Fact]
    public void WeightByPlannedTimeAndExcludeRejects()
    {
        var result = BoardEfficiency.From([(100,0,1,100,0),(900,400,2,250,75)]);
        Assert.Equal(new BoardEfficiency(45,2,false),result);
    }

    [Fact]
    public void MissingDataAndZeroOutputDiffer()
    {
        Assert.Null(BoardEfficiency.From([]).Percent);
        Assert.Equal(0m,BoardEfficiency.From([(600,600,2,0,0)]).Percent);
    }

    [Fact]
    public void ImpossibleSampleFlagsEntireGroup()
    {
        Assert.Equal(new BoardEfficiency(null,2,true),BoardEfficiency.From([(100,100,1,1,0),(100,0,1,50,0)]));
        Assert.Equal(new BoardEfficiency(110,1,true),BoardEfficiency.From([(100,0,1,110,0)]));
    }
}
