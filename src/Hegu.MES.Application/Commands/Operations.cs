namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
sealed partial class CommandExecution
{
    async Task Operations()
    {
        switch (action)
        {
            case "recallHold":
            case "recallConfirm":
            case "recallClear":
            case "recallIsolate":
            case "recallNotify":
            case "recallReceive":
            case "recallDispose":
            case "recallClose":
                lot = "";
                (note, qty) = await store.Support.Recall(p, action, b, actor, id, EventWithNote);
                logged = true; break;
            case "policy":
                note = await store.Support.Policy(p); qty = 0; break;
            case "incidentClaim":
            case "incidentNote":
                note = await store.Support.Update(p, action, actor, role); qty = 0; break;
            case "deviceFault":
            case "deviceRestore":
                Require(batch == "" && lot == "" && wo == "", "请按产线工位登记故障");
                sourceDevice = p.Need("target"); qty = 0;
                note = $"{p.Int("line")} 号线 · {sourceDevice} · {p.Need("note")}";
                await Event(); logged = true;
                await store.Identity.Fault(staff, p, action == "deviceRestore"); break;
            case "scannerStart":
            case "scannerFinish":
                Require(batch == "" && lot == "" && wo == "" && qty == 0, "设备联调不可提交生产数据");
                note = await store.Identity.ScanTrial(staff, p, response, action == "scannerFinish");
                break;
            case "trialStart":
            case "trialFinish":
                Require(batch == "" && lot == "" && wo == "", "试打不可关联业务批次");
                qty = 0; note = p.Need("printer"); await Event(); logged = true;
                note = await store.Printing.Trial(staff, p, response, action == "trialFinish");
                await store.Audit.UpdateDescription(note, id); break;
            case "schedule":
                note = await store.Support.Configure(staff, p); qty = 0; break;
            case "undoFeed":
            case "adjustReport":
                {
                    Running();
                    original = p.Need("original");
                    if (action == "undoFeed")
                    {
                        var reversal = await store.Support.Undo(b, p);
                        sourceDevice = reversal.Device; lot = reversal.Lot;
                        qty = -reversal.Quantity; note = $"{original} · {p.Need("note")}";
                    }
                    else
                    {
                        var reason = p.Need("note");
                        var change = await Reports.Correct(original, p.Int("revision"), p.Need("qty") == "0" ? 0 : p.Int("qty"),
                            b.Num("qty"), b.Num("packed"), b.Num("labeled"),
                            !IsIntermediate && b["config"]?["printing"]?.ToString() == "报工打印", async () =>
                            {
                                await store.Production.RequireRunningLine(wo);
                                await store.Quality(batch).CheckStep("report");
                            });
                        sourceDevice = change.Original.Device; lot = ""; qty = change.Delta; note = change.Describe(reason);
                    }
                    break;
                }
            case "shiftSubmit":
            case "shiftAccept":
                Require(batch == "" && lot == "" && wo == "" && qty == 0, "交接班请按产线登记");
                note = await store.Support.Record(staff, p, action == "shiftAccept");
                break;
            case "checkfeed":
                {
                    Require(batch != "" && lot != "", "缺少原始投料信息");
                    note = "核对回执 · 原投料未入账，已取消该操作号";
                    qty = 0; response["recorded"] = false; break;
                }
        }
    }
}
