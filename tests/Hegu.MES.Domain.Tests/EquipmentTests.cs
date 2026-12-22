using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;

public class EquipmentTests
{
    [Fact]
    public void CalculateWithoutCompoundingRounding()
    {
        var x=Effectiveness.Calculate(3600,600,10,240,12);
        Assert.Equal(new Effectiveness(83.33m,80,95,63.33m,false),x);
    }
    [Fact]
    public void EmptyShiftPreservesUnknownRates()
    {
        Assert.Equal(new Effectiveness(0,null,null,0,false),Effectiveness.Calculate(3600,3600,10,0,0));
        Assert.Equal(new Effectiveness(0,null,100,null,true),Effectiveness.Calculate(3600,3600,10,1,0));
    }
    [Fact]
    public void InvalidCountsAndUnrealisticPerformanceAreVisible()
    {
        Assert.Throws<Rule>(()=>Effectiveness.Calculate(3600,0,10,4,5));
        Assert.Throws<Rule>(()=>Effectiveness.Calculate(3600,3601,10,0,0));
        var x=Effectiveness.Calculate(3600,0,10,720,0);
        Assert.True(x.Abnormal);
        Assert.Equal(200m,x.Performance);
    }
    [Fact]
    public void RepairRequiresAssignedTechnicianAndOtherReviewer()
    {
        var job=new RepairJob("维修中","li","",2);
        Assert.Throws<Rule>(()=>job.Transition("repairFinish","yang",2,""));
        Assert.Throws<Rule>(()=>job.Transition("repairFinish","li",1,""));
        var review=new RepairJob(job.Transition("repairFinish","li",2,""),"li","li",3);
        Assert.Throws<Rule>(()=>review.Transition("repairAccept","li",3,"通过"));
        Assert.Equal("维修中",review.Transition("repairAccept","yang",3,"返工"));
        Assert.Equal("已验收",review.Transition("repairAccept","yang",3,"通过"));
    }
}
