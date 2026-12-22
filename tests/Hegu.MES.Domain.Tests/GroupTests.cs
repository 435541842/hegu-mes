using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;

public sealed class GroupTests
{
    [Theory]
    [InlineData("WEST-2",true)]
    [InlineData("site.one",false)]
    [InlineData("1A",false)]
    [InlineData("A/../B",false)]
    public void Code(string code,bool valid)=>Assert.Equal(valid,GroupWorkflow.Code(code));

    [Fact] public void ReceivingIsLocalAndOnlyOnce()
    {
        Assert.Equal("已收货",GroupWorkflow.Next("调拨","在途","groupReceive",false,true,false));
        Assert.Throws<Rule>(()=>GroupWorkflow.Next("调拨","在途","groupReceive",true,false,false));
        Assert.Throws<Rule>(()=>GroupWorkflow.Next("调拨","已收货","groupReceive",false,true,false));
        Assert.Throws<Rule>(()=>GroupWorkflow.Next("计划","待处理","groupImport",false,true,false));
    }
    [Fact] public void RejectionRequiresPhysicalReturn()
    {
        var state=GroupWorkflow.Next("调拨","在途","groupReceive",false,true,true);
        Assert.Equal("退回中",state);
        Assert.Throws<Rule>(()=>GroupWorkflow.Next("调拨",state,"groupReceive",false,true,false));
        Assert.Equal("已退回",GroupWorkflow.Next("调拨",state,"groupBack",true,false,false));
    }
}
