using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class LabTests
{
    static readonly DateTimeOffset Start=DateTimeOffset.UnixEpoch;
    static readonly LabPoint Basic=new("理化","指标","方法","单位",0,1,"",0,true);
    static readonly LabPoint Later=new("稳定性","外观","方法","",null,null,"符合",5,false);
    static LabProtocol Spec=>new("测试依据",10,[Basic,Later]);
    static LabProgress Run(LabProgress current,string action,string who,int point=0,string value="",int day=0,
        LabProtocol? spec=null,bool measured=false)=>current.Move(spec??Spec,action,point,value,"报告"+day,
            who,measured,Start,Start.AddDays(day));

    [Fact]
    public void FollowUpFailureReopensReleasedSample()
    {
        var p=Run(LabProgress.New,"检验","A",1,"1");
        Assert.Equal(Start.AddDays(5),p.NextDue(Spec,Start));
        Assert.Throws<Rule>(()=>Run(p,"复核","A",measured:true));
        p=Run(p,"复核","B");
        Assert.Throws<Rule>(()=>Run(p,"模拟放行","B"));
        p=Run(p,"模拟放行","C");
        Assert.Throws<Rule>(()=>Run(p,"检验","A",2,"符合",4));
        Assert.Throws<Rule>(()=>Run(p,"处置","C",day:10));
        Assert.Throws<Rule>(()=>Run(p,"检验","C",2,"符合",5));
        p=Run(p,"检验","A",2,"异常",5);
        Assert.Equal("隔离",p.Phase);
        Assert.Throws<Rule>(()=>Run(p,"复核","B"));
        p=Run(p,"复测","A",2,"符合",6);
        Assert.Equal("待复核",p.Phase);
        p=Run(Run(p,"复核","B"),"模拟放行","C");
        Assert.Throws<Rule>(()=>Run(p,"处置","C",day:9));
        p=Run(p,"处置","C",day:10);
        Assert.True(p.Disposed);
        Assert.Throws<Rule>(()=>Run(p,"处置","C",day:11));
    }

    [Fact]
    public void MandatoryCheckpointBlocksBeforeDue()
    {
        var spec=Spec with {Points=[Basic,Later with {Blocking=true}]};
        var p=Run(LabProgress.New,"检验","A",1,"0",spec:spec);
        Assert.Equal("待检",p.Phase);
        Assert.Throws<Rule>(()=>Run(p,"复核","B",spec:spec));
        Assert.Equal("待复核",Run(p,"检验","A",2,"符合",5,spec).Phase);
    }

    [Fact]
    public void InvalidProtocolsFail()
    {
        Spec.Validate();
        foreach(var bad in new[]{Later with{Day=11},Basic with{Low=2},Basic with{Blocking=false},
            Basic with{Expected="符合"},Basic})
            Assert.Throws<Rule>(()=>new LabProtocol("依据",10,[Basic,bad]).Validate());
        Assert.Throws<Rule>(()=>new LabProtocol("依据",10,[Later]).Validate());
    }

    [Theory]
    [InlineData("")]
    [InlineData("1e-2")]
    [InlineData("0.1234567")]
    [InlineData("1,000")]
    public void NumericInputIsStrict(string v)=>Assert.Throws<Rule>(()=>Basic.Evaluate(v));
}
