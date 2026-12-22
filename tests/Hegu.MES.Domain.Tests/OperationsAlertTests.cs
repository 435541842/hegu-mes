using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class OperationsAlertTests
{
    readonly OperationsAlert open = new("待认领","",true);

    [Fact]
    public void RecoveryIsNotClosure()
    {
        var assigned = open.Handle("a","认领");
        Assert.Equal(403,Assert.Throws<Rule>(() => assigned.Handle("b","提交处理")).Status);
        var submitted = assigned.Handle("a","提交处理");
        Assert.Equal(409,Assert.Throws<Rule>(() => submitted.Handle("b","复核关闭")).Status);
        var healthy = submitted.Detect(false);
        Assert.Equal("待复核",healthy.State);
        Assert.Equal(403,Assert.Throws<Rule>(() => healthy.Handle("a","复核关闭")).Status);
        var closed = healthy.Handle("b","复核关闭");
        Assert.Equal("已关闭",closed.State);
        Assert.Throws<Rule>(() => closed.Handle("a","认领"));
    }

    [Fact]
    public void RelapseReturnsWorkToOwner()
    {
        var review = open.Handle("a","认领").Handle("b","接管").Handle("b","提交处理");
        var relapsed = review.Detect(false).Detect(true);
        Assert.Equal(new OperationsAlert("处理中","b",true),relapsed);
        Assert.Equal(relapsed,review.Handle("c","退回"));
        Assert.Throws<Rule>(() => review.Handle("b","退回"));
        Assert.Throws<Rule>(() => relapsed.Handle("a","复核关闭"));
    }
}
