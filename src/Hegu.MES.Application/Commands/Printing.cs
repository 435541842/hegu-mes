namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
sealed partial class CommandExecution
{
    async Task Printing()
    {
        switch (action)
        {
            case "stock":
                {
                    Batch.Store();
                    await store.Dispatch.StoreBatch(batch); qty = b.Num("qty"); break;
                }
            case "print":
                {
                    Require(b.Count > 0, "请选择批次"); await Print(p.Int("qty"), id); break;
                }
            case "printer":
                note = await store.Printing.Save(p); qty = 0; break;
            case "printcheck":
            case "reroute":
            case "printed":
                note = await store.Printing.Process(p, action);
                if (action != "printed") qty = 0;
                break;
        }
    }
}
