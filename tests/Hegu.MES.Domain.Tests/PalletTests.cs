using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;

public class PalletTests
{
    readonly Pallet pallet=new("PL01","A",4,2);
    [Fact]
    public void OriginAndRevisionMustBothMatch()
    {
        pallet.Verify("A",2);
        Assert.Throws<Rule>(()=>pallet.Verify("A",1));
        Assert.Throws<Rule>(()=>pallet.Verify("B",2));
    }
    [Fact]
    public void FinishedGoodsAreWholeCases()
    {
        Assert.Equal(2.75m,pallet.Pick(1.25m,false));
        Assert.Equal(0,pallet.Pick(4,true));
        Assert.Throws<Rule>(()=>pallet.Pick(1.25m,true));
        Assert.Throws<Rule>(()=>pallet.Pick(5,false));
        Assert.Throws<Rule>(()=>pallet.Pick(0,false));
    }
    [Fact]
    public void CapacityAndZoneAreEnforced()
    {
        Pallet.ValidateBin("冷库","冷库",1,true);
        Assert.Throws<Rule>(()=>Pallet.ValidateBin("冷库","原料库",1,true));
        Assert.Throws<Rule>(()=>Pallet.ValidateBin("冷库","冷库",0,true));
        Assert.Throws<Rule>(()=>Pallet.ValidateBin("冷库","冷库",1,false));
    }
}
