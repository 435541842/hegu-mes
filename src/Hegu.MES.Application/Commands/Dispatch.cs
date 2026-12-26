namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
sealed partial class CommandExecution
{
    async Task Dispatch()
    {
        var product = Batch;
        await NoIssues();
        if (action == "release")
        {
            var release = new ReleaseBatch(batch, Units);
            if(industry!=null)product.ReleaseIndustry(release.Sample,industry);
            else product.Release(release.Sample, int.Parse(await store.Dispatch.PassedInspections(release.Batch)));
            await store.Dispatch.Release(release.Batch, release.Sample);
        }
        else
        {
            var ship = new ShipBatch(batch, Units, p.Need("customer"), Code("SO"));
            product.Ship(ship.Slip, ship.Quantity);
            await store.Storage.CheckAvailable("",batch,b.Num("qty")-b.Num("shipped")-ship.Quantity);
            await store.Inventory.Partner("客户", ship.Customer);
            response["slip"] = ship.Slip;
            note = ship.Customer + " · " + ship.Slip;
            await Event();
            logged = true;
            await store.Dispatch.Ship(id, ship.Batch, ship.Quantity, ship.Customer, ship.Slip);
            var sale=await store.Sales.LinkShipment(id,ship.Batch,ship.Customer,ship.Quantity,p.Str("sale"),p.Str("exchange"));
            if(sale!="")response["sale"]=sale;
            await store.Dispatch.IncreaseShipped(ship.Batch, ship.Quantity);
        }
        foreach (var message in product.Events) await store.Dispatch.Enqueue(id, message);
    }
}
