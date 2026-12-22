using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;

public class ScheduleTests
{
    static readonly DateOnly Day=new(2026,12,17);
    static readonly ScheduleProduct P=new("A","原味",["麦"],new(){["麦"]=1},1,["小麦"],false,false);
    static readonly ScheduleLine L=new(1,1,true,["A","B"],"",480,960,60,5,4,10,40,[]);
    static ScheduleJob Job(string code,int qty=20)=>new(code,"A",1,qty,Day,Day,null);
    static ScheduleData Data(params ScheduleJob[] jobs)=>new(Day,480,2,0,[L],[],[P],jobs,
        [new("麦",Day.AddDays(1),100)],[],[],[],[]);
    static ScheduleResult Plan(ScheduleData d,string urgent="")=>FiniteSchedule.Build(d,"交期优先",urgent);
    [Fact] public void NoOverlapOrDoubleCounting()
    {
        var p=Plan(Data(Job("1",40),Job("2",40),Job("3",30)));
        Assert.Equal(80,p.Boxes);
        Assert.Equal(50,p.Lost);
        Assert.Equal(p.Slots[0].End,p.Slots[1].Start);
        Assert.Contains("缺料",Assert.Single(p.Waiting).Reason);
    }
    [Fact] public void KnownAllergenChangeRequiresCleaningEvenOnSameLine()
    {
        var d=Data(Job("1")) with {Tails=[new(1,"B",1,["乳"])]};
        var slot=Assert.Single(Plan(d).Slots);
        Assert.Equal(40,slot.Clean);
        Assert.Equal(10,slot.Setup);
        Assert.Equal(550,slot.End);
    }
    [Fact] public void UnknownAllergensAreConservative()
    {
        var d=Data(Job("1"),Job("2")) with {Products=[P with {Allergens=null}]};
        Assert.Equal(90,Plan(d).Lost);
    }
    [Fact] public void IneligibleJobsDoNotConsumeAnyIngredient()
    {
        var b=P with {Code="B",Bom=["麦","糖"],Rates=new(){["麦"]=1,["糖"]=1}};
        var d=Data(Job("1",90) with {Product="B"},Job("2",100)) with {Products=[P,b]};
        Assert.Equal("2",Assert.Single(Plan(d).Slots).Job.Code);
    }
    [Fact] public void AttendanceAndExpiry()
    {
        var d=Data(Job("x")) with {Profiles=[L with {Calendar=[new(Day,2)]}]};
        Assert.Equal(1,Assert.Single(Plan(d).Slots).Late);
        Assert.Contains("有效期",Assert.Single(Plan(d with {Stock=[new("麦",Day,100)]}).Waiting).Reason);
    }
    [Fact] public void BusyOrStoppedLinesNotUsed()
    {
        var d=Data(Job("x"));
        Assert.Empty(Plan(d with {Busy=[1]}).Slots);
        Assert.Empty(Plan(d with {Profiles=[L with {Machine="M"}],Machines=[new("M","设备",1,"箱",90,true,true)]}).Slots);
    }
    [Fact] public void RunningDemandTakesPriority()
    {
        var d=Data(Job("1",60)) with {Holds=[new("麦",41)]};
        Assert.Empty(Plan(d).Slots);
        Assert.Empty(Plan(d with {Holds=[new("麦",null)]}).Slots);
    }
    [Fact] public void LimitIncludesPreviousJobsButResetsAtMidnight()
    {
        var d=Data(Job("1",50),Job("2",40)) with {Limits=[new(1,Day,80)]};
        Assert.Equal(Day.AddDays(1),Plan(d).Slots.Last().Day);
        Assert.Equal("2",Plan(d,"2").Slots[0].Job.Code);
    }
    [Fact] public void NoShortcutsOnChangedRecipe()
    {
        var d=Data(Job("x"));
        Assert.Empty(Plan(d with {Products=[P with {Changed=true}]}).Slots);
        Assert.Empty(Plan(d with {Products=[P with {Stopped=true}]}).Slots);
        Assert.Empty(Plan(d with {Products=[P with {Rates=[]}]}).Slots);
    }
    [Fact] public void GroupByProductCutsSetup()
    {
        var d=Data(Job("1"),Job("2") with {Product="B"},Job("3")) with {Products=[P,P with {Code="B"}]};
        Assert.True(FiniteSchedule.Build(d,"减少换线","").Lost<Plan(d).Lost);
    }
    [Fact] public void BoundInputAndDuration()
    {
        Assert.Throws<Rule>(()=>Plan(Data(Job("1")),"不存在"));
        Assert.Throws<Rule>(()=>Plan(Data(Enumerable.Repeat(Job("1"),501).ToArray())));
        Assert.Throws<Rule>(()=>(L with {Clean=0}).Validate());
        var d=Data(Job("1",10000000)) with {Stock=[new("麦",Day,10000000)],Profiles=[L with {Machine="M"}],
            Machines=[new("M","设备",1,"箱",999999999,true,false)]};
        Assert.Empty(Plan(d).Slots);
    }
}
