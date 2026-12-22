using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;
public sealed class StorageAutomationTests
{
    [Fact] public void CheckBounds()
    {
        StorageAutomation.Thresholds(0,0.001m);
        Assert.Throws<Rule>(()=>StorageAutomation.Thresholds(null,4));
        Assert.Throws<Rule>(()=>StorageAutomation.Thresholds(3,3));
        Assert.Throws<Rule>(()=>StorageAutomation.Thresholds(3.0001m,5));
    }
    [Fact] public void OnlyLightsCanPickPartialPallets()
    {
        var pallet=new Pallet("PL","A",4,1);
        StorageAutomation.TaskQuantity(pallet,"电子标签","",1,true);
        Assert.Throws<Rule>(()=>StorageAutomation.TaskQuantity(pallet,"电子标签","",1.5m,true));
        Assert.Throws<Rule>(()=>StorageAutomation.TaskQuantity(pallet,"AGV","B",3,false));
        Assert.Throws<Rule>(()=>StorageAutomation.TaskQuantity(pallet,"AGV","A",4,false));
        Assert.Throws<Rule>(()=>StorageAutomation.TaskQuantity(pallet,"RFID","B",4,false));
    }
    [Fact] public void MatchConfirmation()
    {
        StorageAutomation.Match("AGV","wmsMove","待扫码确认","B","B",4,4);
        Assert.Throws<Rule>(()=>StorageAutomation.Match("AGV","wmsMove","执行中","B","B",4,4));
        Assert.Throws<Rule>(()=>StorageAutomation.Match("AGV","wmsMove","待扫码确认","B","A",4,4));
        Assert.Throws<Rule>(()=>StorageAutomation.Match("电子标签","wmsPick","待扫码确认","","",4,3));
    }
}
