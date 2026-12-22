namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
sealed partial class CommandExecution
{
    async Task Packaging()
    {
        switch (action)
        {
            case "pack":
                {
                    int n = Units;
                    Batch.Pack(n, b["config"]?["failure"]?.ToString() == "继续装箱后补贴" ? null : int.Parse(await store.Dispatch.Printed(batch)));
                    await store.Dispatch.Pack(batch, n); break;
                }
            case "label":
                {
                    var n = Units;
                    var printed = int.Parse(await store.Dispatch.Printed(batch));
                    Batch.Label(n, printed);
                    await store.Dispatch.Label(n, batch); break;
                }
        }
    }
}
