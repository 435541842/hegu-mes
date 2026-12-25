namespace Hegu.MES.Domain.Tests;

using Hegu.MES.SharedKernel;

public class MetrologyTests
{
    [Theory]
    [InlineData("g","mg",125,25)]
    [InlineData("kg","g",101,1)]
    [InlineData("L","mL",110,10)]
    [InlineData("升","mL",110,10)]
    [InlineData("mL","L",0.0001,0)]
    public void DecimalConversions(string stock,string unit,decimal gross,decimal tare)
    {
        var b=MeasureBasis.Create("A",stock,0,0.05m,2,0,0);
        Assert.Equal(0.1m,b.Evaluate(unit,gross,tare,2).Quantity);
    }

    [Fact]
    public void ToleranceEndpointsAndPackMass()
    {
        var b=MeasureBasis.Create("A","袋",1,0.5m,10,1,2);
        Assert.True(b.Evaluate("g",495,0,1).Passed);
        Assert.True(b.Evaluate("g",505,0,1).Passed);
        Assert.False(b.Evaluate("g",506,0,1).Passed);
        Assert.False(b.Evaluate("g",494,0,1).Passed);
        Assert.Throws<Rule>(()=>b.Evaluate("mg",1,0,1));
        Assert.Throws<Rule>(()=>b.Evaluate("mL",1,0,1));
        Assert.Throws<Rule>(()=>b.Evaluate("g",5,5,1));
        Assert.Throws<Rule>(()=>b.Evaluate("g",5,0,11));
        Assert.Throws<Rule>(()=>MeasureBasis.Create("A","kg",2,1,1,0,0));
    }

    [Fact]
    public void CountConversionNeedsExplicitMapping()
    {
        var b=MeasureBasis.Create("A","箱",0,0.5m,4,0,1,"瓶",24);
        Assert.True(b.Evaluate("瓶",12,0,1).Passed);
        Assert.Throws<Rule>(()=>b.Evaluate("瓶",1,0,1));
        Assert.Throws<Rule>(()=>b.Evaluate("瓶",1.5m,0,1));
        Assert.Throws<Rule>(()=>b.Evaluate("支",12,0,1));
        Assert.Throws<Rule>(()=>MeasureBasis.Create("A","箱",0,1,1,100,0));
        Assert.Throws<Rule>(()=>MeasureBasis.Create("A","L",0,1,1,0,0,"瓶",24));
    }

    [Theory]
    [InlineData("0.0000001")]
    [InlineData("1,000")]
    [InlineData("0.1e2")]
    [InlineData("-1")]
    [InlineData(" 1")]
    [InlineData("")]
    [InlineData("1000000001")]
    public void RejectImpreciseInput(string input) => Assert.Throws<Rule>(()=>MeasureBasis.Read(input));
}
