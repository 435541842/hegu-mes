namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
sealed partial class CommandExecution
{
    async Task Orders()
    {
        switch (action)
        {
            case "order":
                {
                    wo = Code("MO"); var product = p.Need("product"); var line = p.Int("line");
                    await store.Development.EnsureAvailable(product);
                    Require(await store.Production.CreateOrder(wo, product, line, p.Int("qty")) == 1, "产品未建档");
                    response["wo"] = wo; break;
                }
            case "start":
                {
                    var order = await store.Production.LockPlannedOrder(wo);
                    await store.Production.RequireRunningLine(wo);
                    await store.Development.EnsureAvailable(order.Need("product"));
                    new WorkOrder(order.Str("state"), order.Int("plan"), 0).Start(await store.Production.IsLineBusy(order.Int("line")));
                    batch = Code("CP");
                    await store.Production.StartOrder(wo);
                    await store.Production.StartBatch(batch, wo);
                    await store.Production.BindInstructions(batch);
                    b = await store.Production.FindBatch(batch);
                    if(b["rules"]?["plmVersion"]!=null)await store.Development.CheckBatch(batch);
                    if (b["config"]?["printing"]?.ToString() == "提前打印") await Print(order.Int("plan"), id);
                    response["batch"] = batch; break;
                }
        }
    }
}
