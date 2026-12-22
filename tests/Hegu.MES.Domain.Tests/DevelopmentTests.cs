using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;
public class DevelopmentTests
{
    static readonly DesignMaterial grain=new("R","米","主料","袋",5,1,new Nutrition(1200,10,2,50,40),["麦"],"留档",8,1);
    static readonly DesignMaterial bag=new("P","标签","包材","件",null,null,null,null,null,0.1m,1);
    [Fact] public void CalculateByFinishedWeight()
    {
        var result=FormulaEstimate.Calculate([new(grain,0.2m,null),new(bag,10,null)],10,80,2);
        Assert.Equal(0.8m,result.CaseKg);
        Assert.Equal(1m,result.FoodKg);
        Assert.Equal(4.6m,result.TotalCost);
        Assert.Equal(12.5m,result.Nutrition!.Protein);
        Assert.Equal(["麦"],result.Allergens);
        Assert.Empty(result.Missing);
    }
    [Fact] public void MissingPriceIsNotFree()
    {
        var result=FormulaEstimate.Calculate([new(grain with { Price=null },1,null)],10,500,0);
        Assert.Null(result.MaterialCost);
        Assert.Null(result.TotalCost);
        Assert.Single(result.Missing);
    }
    [Fact] public void MissingFoodDataIsNotZero()
    {
        var r=FormulaEstimate.Calculate([new(grain with { Kg=null,Nutrients=null,Allergens=null },1,null)],1,100,0);
        Assert.Null(r.FoodKg);
        Assert.Null(r.Nutrition);
        Assert.Equal(2,r.Missing.Length);
    }
    [Fact] public void DuplicateItemsAndPackingOnlyAreInvalid()
    {
        Assert.Throws<Rule>(()=>FormulaEstimate.Calculate([new(grain,1,null),new(grain,2,null)],10,100,1));
        Assert.Throws<Rule>(()=>FormulaEstimate.Calculate([new(bag,1,null)],10,100,1));
        Assert.Throws<Rule>(()=>new Nutrition(12,12,50,50,11).Validate());
    }
    [Theory]
    [InlineData("研发中","plmSubmit")]
    [InlineData("试制失败","plmSubmit")]
    [InlineData("待审批","plmRelease")]
    [InlineData("已驳回","plmRelease")]
    [InlineData("已替换","plmRetire")]
    [InlineData("停用","plmTrial")]
    public void CannotSkipState(string status,string action)=>
        Assert.Throws<Rule>(()=>DesignWorkflow.Next(status,action,"通过",false));
    [Fact] public void CannotApproveOwnDesign()=>
        Assert.Equal(403,Assert.Throws<Rule>(()=>DesignWorkflow.Next("待审批","plmReview","通过",true)).Status);
}
