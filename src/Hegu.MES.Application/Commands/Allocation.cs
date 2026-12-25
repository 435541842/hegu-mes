namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    Modules.Inventory.LineStock LineStock => new(store.Stock);

    async Task Allocation(WeighingInput? weighing)
    {
        Running();
        var target = action is "feed" or "reserve" ? device : p.Need("target");
        sourceDevice = target;
        if (action is "feed" or "reserve" or "correct" or "handover") await ValidLot();
        if (action == "feed")
        {
            if(weighing!=null)
            {
                var measured=await new WeighMaterial(store.Stock).Execute(id,batch,lot,target,qty,weighing);
                response["remaining"]=measured.Remaining;
                var r=measured.Result;
                response["weighing"]=System.Text.Json.JsonSerializer.SerializeToNode(r,System.Text.Json.JsonSerializerOptions.Web);
                note=$"精密称量 · {r.Gross} − {r.Tare} = {r.Net} {r.Unit} · 目标 {r.Target} ± {r.Margin} {r.StockUnit} · "+
                    (weighing.Sample==null?"手工":weighing.Machine+" / "+weighing.Sample);
                return;
            }
            var result = await new FeedMaterial(store.Stock).Execute(new ScanMaterial(batch, lot, target, Units));
            response["remaining"] = result.Remaining;
            return;
        }

        if (action == "reserve")
        {
            response["expires"] = await LineStock.Reserve(id, new ScanMaterial(batch, lot, target, Units),
                actor, p.Need("terminal"));
            return;
        }
        var move = new MaterialMovement(batch, lot, target, qty);
        if (action is "correct" or "handover") note = p.Need("note");
        if (action == "handover")
        {
            var dest = p.Need("dest");
            Registered(dest);
            await Available(dest);
            response["remaining"] = await LineStock.Handover(id, move, dest);
            note = target + " → " + dest + " · " + note;
        }
        else response["remaining"] = await LineStock.Withdraw(move, action == "return");
    }
}
