namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    Modules.Inventory.LineStock LineStock => new(store.Stock);

    async Task Allocation()
    {
        Running();
        var target = action is "feed" or "reserve" ? device : p.Need("target");
        sourceDevice = target;
        if (action is "feed" or "reserve" or "correct" or "handover") await ValidLot();
        if (action == "feed")
        {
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
