using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;
public class WorkforceTests
{
    static readonly DateTime Start=new(2026,12,15,20,0,0),End=Start.AddHours(12);
    static readonly PayInput Worker=new("E1","示例","烘焙",DateOnly.FromDateTime(Start),"夜班",1,"甲","包装岗",
        "出勤",480,2,"计时加计件",20,1.5m,1,100,0,true);
    [Fact] public void CrossMidnight()
    {
        var time=new Attendance(Start,End,60);
        Assert.Equal(660,time.Minutes("出勤",Start,End,End));
        Assert.Throws<Rule>(()=>time.Minutes("出勤",Start,End,Start));
        Assert.Throws<Rule>(()=>time.Minutes("出勤",Start.AddMinutes(1),End,End));
        Assert.Throws<Rule>(()=>time.Minutes("请假",Start,End,End));
    }
    [Fact] public void LeaveAndAbsence()
    {
        var no=new Attendance(null,null,0);
        Assert.Equal(0,no.Minutes("请假",Start,End,Start));
        Assert.Throws<Rule>(()=>no.Minutes("缺勤",Start,End,Start));
        Assert.Equal(0,no.Minutes("缺勤",Start,End,End));
    }
    [Theory]
    [InlineData("计时",0,0)]
    [InlineData("计件",1,1)]
    [InlineData("计时加计件",1,0)]
    [InlineData("未知",100,1)]
    public void InvalidRate(string mode,int h,int p)=>Assert.Throws<Rule>(()=>Wages.Validate(mode,h,p));
    [Fact] public void ExactSplitAndRounding()
    {
        var calc=Wages.Calculate([Worker,Worker with {Employee="2",Minutes=240,Hourly=0},
            Worker with {Employee="3",Minutes=240,Piece=0},Worker with {Employee="4",Minutes=0,Status="请假"}]);
        Assert.Equal([260m,50m,80m,0m],calc.Select(x=>x.Total).ToArray());
        Assert.Equal(100m,calc.Sum(x=>x.Share));
        Assert.Equal(0.01m,Wages.Calculate([Worker with {Minutes=1,Hourly=0.3m}])[0].TimePay);
    }
    [Fact] public void SeparateCrews()
    {
        var items=Wages.Calculate([Worker,Worker with {Line=2},Worker with {Shift="白班"}]);
        Assert.All(items,x=>Assert.Equal(100,x.Share));
    }
    [Fact] public void MissingEvidence()
    {
        var items=Wages.Calculate([Worker with {Pending=1},Worker with {Ended=false},Worker with {Mode=null},
            Worker with {Status="排班",Minutes=0}]);
        Assert.All(items,x=>Assert.NotNull(x.Issue));
    }
}
