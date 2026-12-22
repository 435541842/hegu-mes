namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
sealed partial class CommandExecution
{
    async Task Completion()
    {
        Running(); await store.Quality(batch).CheckStep(action);
        Batch.Close(await store.Production.AwaitingConfirmation(batch), await store.Stock.OutstandingGrant(batch),
            await store.Stock.RemainingStock(batch), await store.Production.MissingIngredient(batch));
        if (IsIntermediate) IntermediateSpec.Packages(b.Num("qty"));
        await store.Production.CloseBatch(batch);
        if (b["config"]?["printing"]?.ToString() == "整批打印") await Print(b.Int("qty"), id);
        var order = await store.Production.LockOrder(wo);
        if (action == "close")
        {
            await store.Production.CompleteOrder(wo);
        }
        else
        {
            var mode = p.Str("mode");
            var job = new WorkOrder(order.Str("state"), order.Int("plan"), int.Parse(await store.Production.TotalProduced(wo)));
            var remaining = job.Split(mode);
            var prod = mode == "同版分批" ? order.Str("product") : p.Need("product");
            if(mode!="同版分批")await store.Development.EnsureAvailable(prod);
            var next = wo;
            if (mode == "拆分工单")
            {
                next = Code("MO");
                await store.Production.ClosePartialOrder(wo, remaining);
                await store.Production.StartChildOrder(next, prod, remaining, wo);
            }
            else if (mode != "同版分批") await store.Production.ChangeVersion(wo, prod);
            var cp = Code("CP");
            await store.Production.StartNextBatch(cp, next, mode=="同版分批"?batch:"");
            await store.Production.BindInstructions(cp);
            b = await store.Production.FindNextBatch(cp);
            if(b["rules"]?["plmVersion"]!=null)await store.Development.CheckBatch(cp);
            if (b["config"]?["printing"]?.ToString() == "提前打印")
            {
                batch = cp; await Print(remaining, id + "-next"); batch = p.Str("batch");
            }
            response["batch"] = cp; note = mode + " → " + cp;
        }
        return;
    }
}
