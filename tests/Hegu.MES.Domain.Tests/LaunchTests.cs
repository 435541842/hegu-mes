namespace Hegu.MES.Domain.Tests;

using Hegu.MES.SharedKernel;

public class LaunchTests
{
    static LaunchEntry[] Entries()=>LaunchReview.Items.Select(k=>new LaunchEntry(k,"通过","a",true)).ToArray();
    [Theory]
    [InlineData("a",false,403)]
    [InlineData("b",true,409)]
    [InlineData("b",false,0)]
    public void IndependentReview(string actor,bool blocked,int status)
    {
        void Sign()=>LaunchReview.Check("整体验收","签核",actor,[..Entries(),new(LaunchReview.Result,"通过","a",true)],false,blocked,true);
        if(status==0)Sign();else Assert.Equal(status,Assert.Throws<Rule>(Sign).Status);
    }
    [Fact] public void RequiresAllRecentPasses()
    {
        var entries=Entries();
        Assert.False(LaunchReview.Complete(entries[1..]));
        entries[0]=entries[0] with {Fresh=false};
        Assert.False(LaunchReview.Complete(entries));
        entries[0]=entries[0] with {Fresh=true,Decision="整改"};
        Assert.False(LaunchReview.Complete(entries));
    }
    [Fact] public void PilotNeedsAssignmentAndCurrentCriticalEvidence()
    {
        var rows=Entries();
        rows[^1]=rows[^1] with {Decision="整改",Owner="a"};
        Assert.Single(LaunchReview.Missing(rows));
        rows[^1]=rows[^1] with {Assigned=true};
        LaunchReview.Check(LaunchReview.Pilot,"签核","b",rows,false,false);
        Assert.Throws<Rule>(()=>LaunchReview.Check(LaunchReview.Full,"签核","b",rows,false,false,true));
        rows[0]=rows[0] with {Decision="整改",Owner="a",Assigned=true};
        Assert.Single(LaunchReview.Missing(rows));
        Assert.Throws<Rule>(()=>LaunchReview.Check(LaunchReview.Pilot,"签核","b",rows,false,false));
    }
    [Fact] public void CannotSkipTrialOrRetrospective()
    {
        foreach(var pilot in new[]{false,true})
            Assert.Throws<Rule>(()=>LaunchReview.Check(LaunchReview.Full,"签核","b",Entries(),false,false,pilot));
        Assert.Throws<Rule>(()=>LaunchReview.Check(LaunchReview.Pilot,"签核","a",Entries(),false,false));
        Assert.Throws<Rule>(()=>LaunchReview.Check(LaunchReview.Pilot,"签核","b",Entries(),false,true));
        LaunchReview.Check(LaunchReview.Pilot,"撤回","b",Entries(),false,true,true);
    }
    [Fact] public void SignedReviewRequiresWithdrawal()
    {
        Assert.Throws<Rule>(()=>LaunchReview.Check(LaunchReview.Items[0],"整改","a",Entries(),true,false));
        LaunchReview.Check("整体验收","撤回","a",Entries(),true,true);
    }
}
