namespace Hegu.MES.ArchitectureTests;

public partial class Boundaries
{
    [Fact]
    public void CompositionRootDoesNotOwnIndividualHttpHandlers()
    {
        var code = Read("src/Hegu.MES.Api/Program.cs");
        Assert.DoesNotMatch(@"\.Map(Get|Post|Put|Delete|Patch|Methods)\s*\(", code);
        Assert.Contains("ApiAccessInventory.Verify(", code);
        Assert.Contains("SessionAccessFilter.Attach(", code);
        Assert.True(code.IndexOf("SessionAccessFilter.Attach(", StringComparison.Ordinal)
            < code.IndexOf("CommandEndpoints.Map(", StringComparison.Ordinal));
    }

    [Fact]
    public void TransferBusinessRulesAreNotReimplementedInAdapters()
    {
        var repository = Read("src/Hegu.MES.Infrastructure/Transfers/TransferQueue.cs");
        Assert.DoesNotContain("TransferControl", repository);
        Assert.DoesNotContain("待确认", repository);
        Assert.DoesNotContain("FileStream", Read("src/Hegu.MES.Api/Transfers.cs"));
        Assert.DoesNotContain("TransferQueue", Read("src/Hegu.MES.Api/Transfers.cs"));
        Assert.Contains("current.Complete(Errors)", Read("src/Hegu.MES.Worker/TransferWorker.cs"));
        Assert.Contains("ITransferStore", Read("src/Hegu.MES.Application/Transfers/TransferService.cs"));
    }
}
