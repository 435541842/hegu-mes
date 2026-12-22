namespace Hegu.MES.Domain.Tests;

public class PlanningTests
{
    static readonly DateOnly Today = new(2026,12,16);
    static readonly PlanItem[] Items = [
        new("R","原料","主料","袋",10), new("S","中间品","半成品","袋",1)];
    static readonly Formula End = new("P","包装",["S"],new() { ["S"]=1 },null,1);
    static readonly Formula Make = new("B","烘烤",["R"],new(){ ["R"]=1.5m },"S",4);
    static Requirement Job(string code,int boxes,int offset=0)=>
        new(code,"P",Today.AddDays(offset),1,boxes,"待开工");

    [Fact]
    public void PackageSurplusAndWarehouseStockAreUsedOnce()
    {
        var plan=MaterialPlan.Build(Today,Items,[End,Make],[new("S",Today,1),new("R",Today,1)],
            [Job("b",2),Job("a",3)]);
        Assert.Equal(1,plan.Needs.Sum(x=>x.Cases));
        Assert.Equal(0.5m,plan.Needs.Single(x=>x.Material=="R").Shortage);
        Assert.Equal("待入库",plan.Jobs.Last().Status);
    }

    [Fact]
    public void ExpiryIsInclusiveAndEarlierExpiringStockIsAllocatedFirst()
    {
        var plan=MaterialPlan.Build(Today,Items,[End,Make],
            [new("S",Today.AddDays(1),2),new("S",Today,3)],
            [Job("a",2),Job("b",2,1),Job("c",1,2)]);
        Assert.Equal(["齐套","齐套","缺料"],plan.Jobs.Select(x=>x.Status));
    }

    [Fact]
    public void SameDayExpectedOutputIsNotReleasedStock()
    {
        var plan=MaterialPlan.Build(Today,Items,[End,Make],[],
            [Job("a",4),Job("b",1) with {Product="B",Supply=1},Job("c",2,1)]);
        Assert.Equal("待入库",plan.Jobs.First().Status);
        Assert.Equal(1,plan.Needs.Sum(n=>n.Cases));
        Assert.Equal(3,plan.Needs.Where(n=>n.Material=="R").Sum(n=>n.Demand));
    }

    [Fact]
    public void ADelayedJobCannotCoverEarlierDemand()
    {
        var plan=MaterialPlan.Build(Today,Items,[End,Make],[],
            [Job("a",4),Job("b",1,1) with {Product="B",Supply=1}]);
        Assert.Equal(1,plan.Needs.Sum(n=>n.Cases));
        Assert.Equal("缺料",plan.Jobs.First().Status);
    }

    [Fact]
    public void LineStockOnlyCoversItsOwnJob()
    {
        var plan=MaterialPlan.Build(Today,Items,[End,Make],[],
            [Job("a",2) with {State="生产中",CurrentOutput=1,Covered=new(){["S"]=4}},Job("b",1)]);
        Assert.Equal(1,plan.Needs.Where(n=>n.Material=="S").Sum(n=>n.Demand));
        Assert.Equal("齐套",plan.Jobs.First().Status);
    }

    [Fact]
    public void AmbiguousAndMissingRatesRequireReview()
    {
        var alternative=Make with {Code="ALT"};
        var plan=MaterialPlan.Build(Today,Items,[End,Make,alternative],[],[Job("a",2)]);
        Assert.Equal("需指定生产配方",plan.Needs.Single().Issue);
        plan=MaterialPlan.Build(Today,Items,[End,Make,alternative with {Preferred=true,Rates=new()}],[],[Job("a",2)]);
        Assert.Equal("ALT",plan.Needs[0].Make);
        Assert.Null(plan.Needs.Last().Demand);
        Assert.Equal("待补标准",plan.Jobs.Single().Status);
    }
}
