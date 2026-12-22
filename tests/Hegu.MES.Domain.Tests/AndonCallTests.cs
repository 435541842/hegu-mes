using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class AndonCallTests
{
    readonly AndonCall call=new("worker","","待响应");
    readonly AndonRole admin=AndonRole.For("admin"), worker=AndonRole.For("worker"), qc=AndonRole.For("qc");

    [Fact]
    public void AssignmentIsNotResponse()
    {
        var assigned=call.Advance("assign","admin",admin,"qc");
        Assert.Equal("待响应",assigned.State);
        Assert.Throws<Rule>(()=>assigned.Advance("accept","admin",admin));
        Assert.Throws<Rule>(()=>assigned.Advance("assign","admin",admin,"worker"));
        var started=assigned.Advance("accept","qc",qc);
        var transferred=started.Advance("assign","admin",admin,"operator");
        Assert.Equal("处理中",transferred.State);
        Assert.Throws<Rule>(()=>transferred.Advance("resolve","qc",qc));
    }

    [Fact]
    public void IndependentReviewMayReturnToWork()
    {
        Assert.Throws<Rule>(()=>call.Advance("accept","worker",admin));
        var processing=call.Advance("accept","admin",admin);
        Assert.Throws<Rule>(()=>processing.Advance("cancel","worker",worker));
        var review=processing.Advance("resolve","admin",admin);
        Assert.Throws<Rule>(()=>review.Advance("rate","admin",admin,rating:5));
        Assert.Throws<Rule>(()=>review.Advance("rate","worker",worker,rating:0));
        Assert.Equal(processing,review.Advance("rework","worker",worker));
        var closed=review.Advance("rate","worker",worker,rating:4);
        Assert.Equal("已关闭",closed.State);
        Assert.Throws<Rule>(()=>closed.Advance("rework","worker",worker));
    }

    [Theory]
    [InlineData("assign")]
    [InlineData("cancel")]
    [InlineData("accept")]
    public void ViewerCannotAct(string action) =>
        Assert.Throws<Rule>(()=>call.Advance(action,"viewer",AndonRole.For("viewer"),"qc"));
}
