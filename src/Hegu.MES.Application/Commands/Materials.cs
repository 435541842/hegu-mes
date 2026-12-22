namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
sealed partial class CommandExecution
{
    async Task Materials()
    {
        switch (action)
        {
            case "freeze":
                {
                    Require(p.Str("value").ToLowerInvariant() is "true" or "false", "请指定冻结或解除");
                    Require(!await store.Intermediate.Pending(lot), "待检半成品只能通过半成品质检放行");
                    Require(await store.Purchasing.Disposition(lot) is not ("待检" or "不合格"), "来料待检或不合格，禁止普通解冻，请走来料检验或退换货");
                    note = p.Need("note");
                    if (p.Flag("value"))
                    {
                        var minutes = StopPolicy.Deadline(p["signMinutes"] == null ? null : p.Int("signMinutes"));
                        Require(await store.Stock.SetFrozen(lot, true) == 1, "批号不存在");
                        var ticket = await store.Stock.Stop(lot, actor, note, id, p.Flag("emergency"), minutes);
                        if (ticket != null) response["ticket"] = ticket.Value;
                    }
                    else
                    {
                        await store.Stock.ReviewStop(lot, actor, note, id, p["ticket"] == null ? 0 : p.Int("ticket"), p["ticket"] == null ? 0 : p.Int("revision"));
                        Require(await store.Stock.SetFrozen(lot, false) == 1, "批号不存在");
                    }
                    note = (p.Flag("value") ? "冻结 · " : "解除 · ") + note; break;
                }
            case "remainder":
                {
                    Running(); var target = p.Need("target"); sourceDevice = target;
                    await LineStock.ReturnRemainder(new MaterialMovement(batch, lot, target, qty));
                    note = target + " · " + p.Need("note"); break;
                }
            case "issue":
                {
                    Running(); var l = await ValidLot();
                    var target = p.Need("target"); Registered(target); await Available(target); sourceDevice = target;
                    await LineStock.Issue(id, new MaterialMovement(batch, lot, target, qty), l,
                        b["config"]?["allocation"]?.ToString() == "指定设备", async remaining =>
                        {
                            note = target + await store.Support.Priority(p, lot);
                            await store.Storage.CheckAvailable(lot, "", remaining);
                        });
                    break;
                }
        }
    }
}
