using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class StopTests
{
    [Theory]
    [InlineData(1,0)]
    [InlineData(0,1)]
    [InlineData(3,2)]
    public void AllDevicesAndReservationsAreRequired(int pending,int unsettled)
    {
        Assert.Throws<Rule>(()=>new StopPolicy(pending,unsettled,"").CanRequest());
        Assert.Throws<Rule>(()=>new StopPolicy(pending,unsettled,"admin").CanReview("qc"));
    }

    [Fact]
    public void ReviewRequiresAnotherPerson()
    {
        new StopPolicy(0,0,"").CanRequest();
        Assert.Throws<Rule>(()=>new StopPolicy(0,0,"").CanReview("qc"));
        var requested=new StopPolicy(0,0,"admin");
        Assert.Throws<Rule>(()=>requested.CanRequest());
        Assert.Throws<Rule>(()=>requested.CanReview("admin"));
        requested.CanReview("qc");
    }

    [Fact]
    public void DeadlineIsBounded()
    {
        Assert.Equal(5,StopPolicy.Deadline(null));
        Assert.Equal(1,StopPolicy.Deadline(1));
        Assert.Equal(30,StopPolicy.Deadline(30));
        Assert.Throws<Rule>(()=>StopPolicy.Deadline(31));
    }
}
