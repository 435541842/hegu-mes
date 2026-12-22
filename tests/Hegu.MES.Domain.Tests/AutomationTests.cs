namespace Hegu.MES.Domain.Tests;

using Hegu.MES.SharedKernel;

public class AutomationTests
{
    static readonly ExtensionForm Form=new("巡检","巡检","现场",1,2,"QC","每日",4,"无",["leader"],false,
        [new("fee","费用","数字",true),new("reason","说明","文本")],[]);
    static readonly FlowPath Yes=new("费用申请",1,"fee",["reason"],[new("通知","已批准")]);
    static readonly FlowPath No=new(null,0,null,null,[new("等待",Minutes:30),new("通知","已登记")]);
    static readonly AutomationPlan Plan=new("分流","表单","F1",1,9,new("fee","大于","100"),Yes,No);

    [Theory]
    [InlineData("100",false)]
    [InlineData("100.01",true)]
    [InlineData("1.1",false)]
    public void BranchBoundary(string amount,bool match)
    {
        Plan.Validate(Form);
        var values=Form.Evaluate(new(){{"fee",amount}});
        Assert.Equal(match,Plan.Matches(Form,values));
    }

    [Theory]
    [InlineData("付款")]
    [InlineData("退款")]
    [InlineData("采购")]
    [InlineData("自定义代码")]
    public void NoFinancialActions(string approval)=>
        Assert.Throws<Rule>(()=>(Plan with {Yes=Yes with {Approval=approval}}).Validate(Form));

    [Theory]
    [InlineData("0.001")]
    [InlineData("-1")]
    [InlineData("100000000000000")]
    public void AmountMustMatchApprovalPrecision(string raw)=>
        Assert.Throws<Rule>(()=>AutomationPlan.AmountOf(Yes,new(){{"fee",raw}}));

    [Fact]
    public void NoHiddenExecutionOrInvalidRules()
    {
        void Reject(FlowPath path)=>Assert.Throws<Rule>(()=>(Plan with {Yes=path}).Validate(Form));
        Reject(Yes with {Steps=[new("等待",Minutes:30)]});
        Reject(Yes with {Steps=[new("等待",Minutes:-1),new("通知","成功")]});
        Reject(Yes with {Steps=[new("命令","run")]});
        Reject(Yes with {Steps=[new("报表")]});
        Reject(Yes with {Show=["unknown"]});
        Reject(No with {Show=["fee"]});
        Assert.Throws<Rule>(()=>(Plan with {No=null}).Validate(Form));
        Assert.Throws<Rule>(()=>(Plan with {Condition=new("reason","大于","1")}).Validate(Form));
        Assert.False((Plan with {Condition=new("reason","不等于","已确认")}).Matches(Form,new()));
    }

    [Fact]
    public void DailyJobsUseChinaStandardTime()
    {
        var p=new AutomationPlan("提醒","每日",null,0,0,null,No,null);
        p.Validate(null);
        var midnight=new DateTimeOffset(2026,12,31,16,0,0,TimeSpan.Zero);
        Assert.Equal(midnight,AutomationPlan.Next(0,midnight.AddSeconds(-1)));
        Assert.Equal(midnight.AddDays(1),AutomationPlan.Next(0,midnight));
        Assert.Throws<Rule>(()=>(p with {Yes=Yes}).Validate(null));
        Assert.Throws<Rule>(()=>(p with {Hour=24}).Validate(null));
    }
}
