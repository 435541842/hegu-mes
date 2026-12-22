using Hegu.MES.SharedKernel;

namespace Hegu.MES.Domain.Tests;

public class TransferJobTests
{
    static readonly TransferJob Preview = new(TransferJob.Import, "预检", "待确认", 3, "v1");

    [Fact]
    public void CancellationBeforeFirstClaimIsValid()
    {
        var unclaimed = Preview with { Attempt = 0, Status = "排队中" };
        Assert.Equal("已取消", unclaimed.Decide("取消", "预检", 0, null, "v2").Status);
    }

    [Fact]
    public void ConfirmationIsTheOnlyPathFromPreviewToPosting()
    {
        var decision = Preview.Decide("确认", "预检", 3, " 清点完毕 ", "v1");
        Assert.Equal(new TransferChange("入账", "排队中", "清点完毕", true), decision);
        Assert.Throws<Rule>(() => Preview.Decide("确认", "预检", 3, " ", "v1"));
        Assert.Throws<Rule>(() => Preview.Decide("确认", "预检", 3, new string('a',201), "v1"));
        Assert.Throws<Rule>(() => (Preview with { Kind = "库存明细" }).Decide("确认", "预检", 3, "清点", "v1"));
        Assert.Throws<Rule>(() => Preview.Complete(0));
    }

    [Theory]
    [InlineData("确认", "待确认")]
    [InlineData("重试", "失败")]
    [InlineData("取消", "处理中")]
    public void WrongStageOrAttemptCannotAffectAnotherExecution(string operation, string status)
    {
        var job = Preview with { Status = status };
        Assert.Equal(409, Assert.Throws<Rule>(() => job.Decide(operation, "导出", 3, "核对", "v1")).Status);
        Assert.Equal(409, Assert.Throws<Rule>(() => job.Decide(operation, "预检", 2, "核对", "v1")).Status);
        Assert.Equal(409, Assert.Throws<Rule>(() => job.Decide(operation, "预检", 4, "核对", "v1")).Status);
    }

    [Theory]
    [InlineData("待确认")]
    [InlineData("处理中")]
    [InlineData("排队中")]
    public void RevokedVersionMayOnlyDiscardAnActiveJob(string status)
    {
        var job = Preview with { Status = status };
        Assert.Equal(new TransferChange("预检", "已取消", null, false), job.Decide("取消", "预检", 3, null, "v2"));
        Assert.Throws<Rule>(() => job.Decide("确认", "预检", 3, "复核", "v2"));
    }

    [Fact]
    public void RetryRetainsStageAndOriginalNote()
    {
        var job = Preview with { Status = "失败", Stage = "入账" };
        Assert.Throws<Rule>(() => job.Decide("重试", "入账", 3, null, "v2"));
        Assert.Equal(new TransferChange("入账", "排队中", null, true), job.Decide("重试", "入账", 3, "覆盖", "v1"));
    }

    [Theory]
    [InlineData("已完成")]
    [InlineData("有错误")]
    [InlineData("已取消")]
    [InlineData("已过期")]
    public void TerminalStatesRejectCommands(string status)
    {
        var job = Preview with { Status = status };
        foreach (var op in new[] { "确认", "重试", "取消" })
            Assert.Throws<Rule>(() => job.Decide(op, "预检", 3, "复核", "v1"));
    }

    [Theory]
    [InlineData("业务导入","预检",0,"待确认",false)]
    [InlineData("业务导入","入账",0,"已完成",true)]
    [InlineData("业务导入","预检",1,"有错误",false)]
    [InlineData("业务导入","入账",1,"有错误",false)]
    [InlineData("库存明细","导出",0,"已完成",false)]
    public void OnlyAnErrorFreePostingCanChangeStock(string kind, string stage, int errors, string status, bool post)
    {
        var job = new TransferJob(kind, stage, "处理中", 3, "v1");
        var outcome = job.Complete(errors);
        Assert.Equal(status, outcome.Status);
        Assert.Equal(post, outcome.PostImport);
    }

    [Fact]
    public void InvalidWorkerCombinationsFailClosed()
    {
        var invalid = new TransferJob("库存明细", "入账", "处理中", 2, "v1");
        Assert.Throws<Rule>(() => invalid.Complete(0));
        Assert.Throws<Rule>(() => (invalid with { Kind = TransferJob.Import }).Complete(-1));
    }
}
