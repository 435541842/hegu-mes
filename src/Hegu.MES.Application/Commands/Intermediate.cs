namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
sealed partial class CommandExecution
{
    bool IsIntermediate => b["rules"]?["wipMaterial"] != null;

    IntermediateOutput IntermediateSpec
    {
        get
        {
            var rules = b["rules"]!.AsObject();
            return new IntermediateOutput(rules.Need("wipMaterial"), rules.Need("outputUnit"), rules.Int("unitsPerCase"));
        }
    }

    async Task Intermediate(IOperationRequest? request)
    {
        Require(IsIntermediate, "请选择半成品生产批次");
        var output = IntermediateSpec;
        var packages = output.Packages(b.Num("qty"));
        switch (request)
        {
            case StageWipRequest stage:
                Batch.Store();
                Require(lot == "", "半成品批号由系统生成");
                lot = Code("WIP");
                qty = packages;
                note = $"{output.Material} · {stage.Zone} · {qty} {output.Unit} · 冻结待检";
                await Event(); logged = true;
                await store.Intermediate.Stage(id, batch, lot, output.Material, qty, stage.Zone);
                await store.Dispatch.StoreBatch(batch);
                response["qty"] = qty;
                response["unit"] = output.Unit;
                break;
            case ReleaseWipRequest release:
                await NoIssues();
                var staged = await store.Intermediate.LockStaged(batch);
                var (balance, expired) = await store.Inventory.ReadBalance(staged.Lot);
                output.Release(b.Str("state"), release.Lot.Trim(), staged.Lot, expired, staged.Checks, packages, balance);
                await store.Stock.SetFrozen(staged.Lot, false);
                await store.Dispatch.Release(batch, release.Qty);
                qty = release.Qty;
                note = $"核对标签放行 · 留样 {qty} 份";
                break;
            default: throw new Rule("半成品指令无效");
        }
        response["lot"] = lot;
    }
}
