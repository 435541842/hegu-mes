namespace Hegu.MES.ArchitectureTests;

public partial class Boundaries
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Inventory")]
    [InlineData("Quality")]
    [InlineData("Purchasing")]
    public void CoreUseCasesOnlyAccessTypedPorts(string name)
    {
        var files = Directory.GetFiles(ProjectFile("src/Hegu.MES.Application/Modules/" + name), "*.cs", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var code = File.ReadAllText(file);
            Assert.DoesNotMatch(@"\b(CommandExecution|ICommandSession|IUnitOfWork|JsonObject|JsonNode|JsonElement|IServiceProvider|IStockRepository|IPurchasing|IProductionRepository)\b", code);
            Assert.DoesNotMatch(@"Modules\.(?!" + name + @"\b)\w+", code);
        }
    }

    [Fact]
    public void AdaptersDoNotCalculateBusinessOutcomes()
    {
        Assert.DoesNotContain("InspectionResult", Read("src/Hegu.MES.Infrastructure/Quality/Quality.cs"));
        Assert.DoesNotContain("严格分批", Read("src/Hegu.MES.Infrastructure/Production/Corrections.cs"));
        Assert.DoesNotContain("received=received+", Read("src/Hegu.MES.Infrastructure/Persistence/Purchasing.cs"));
        Assert.Contains("processing.Decide(", Read("src/Hegu.MES.Infrastructure/Persistence/WorkflowActions.cs"));
        Assert.Contains("processing.Decide(", Read("src/Hegu.MES.Application/Commands/Purchasing.cs"));
    }
}
