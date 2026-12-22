namespace Hegu.MES.Domain.Tests;

using Hegu.MES.SharedKernel;

public sealed class ApprovalTests
{
    static ApprovalNode Node(params string[] names)=>new("审核","会签",60,names);
    [Theory]
    [InlineData("会签",true,1,true,"待会签")]
    [InlineData("会签",true,0,false,"下一节点")]
    [InlineData("会签",true,0,true,"已批准")]
    [InlineData("或签",true,1,true,"已批准")]
    [InlineData("会签",false,1,true,"已驳回")]
    [InlineData("或签",false,1,false,"已驳回")]
    public void Votes(string mode,bool agree,int remaining,bool last,string status)
        =>Assert.Equal(status,ApprovalRoute.Vote(mode,agree,remaining,last));

    [Fact] public void AmountBoundaries(){
        ApprovalBranch[] routes=[new(0,[Node("a")]),new(100,[Node("a"),Node("b")])];
        ApprovalRoute.Validate(routes);
        Assert.Single(ApprovalRoute.Choose(routes,99.999m,"c").Steps);
        Assert.Equal(2,ApprovalRoute.Choose(routes,100,"c").Steps.Length);
        Assert.Throws<Rule>(()=>ApprovalRoute.Choose(routes,100,"b"));
    }
    [Fact] public void WarehouseTieBreak(){
        ApprovalBranch[] routes=[new(0,[Node("a")]),new(0,[Node("b")],"冷库"),new(500,[Node("c")])];
        ApprovalRoute.Validate(routes);
        Assert.Equal("冷库",ApprovalRoute.Choose(routes,200,"other","冷库").Zone);
        Assert.Equal("",ApprovalRoute.Choose(routes,200,"other","包材库").Zone);
        Assert.Equal(500,ApprovalRoute.Choose(routes,500,"other","冷库").Minimum);
    }
    [Fact] public void InvalidDesigns(){
        Assert.Throws<Rule>(()=>ApprovalRoute.Validate([new(1,[Node("a")])]));
        Assert.Throws<Rule>(()=>ApprovalRoute.Validate([new(0,[Node("a"),Node("a")])]));
        Assert.Throws<Rule>(()=>ApprovalRoute.Validate([new(0,[Node("a")]),new(0,[Node("b")])]));
        Assert.Throws<Rule>(()=>ApprovalRoute.Validate([new(0,[Node("a") with{Minutes=0}])]));
    }
}
