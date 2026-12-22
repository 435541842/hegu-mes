namespace Hegu.MES.Application;

using System.Text.Json.Nodes;

sealed partial class CommandExecution
{
    static GrantWindow Window(JsonObject grant) =>
        new(DateTimeOffset.Parse(grant.Str("issued")), DateTimeOffset.Parse(grant.Str("expires")));

    DateTimeOffset? Occurrence => DateTimeOffset.TryParse(p.Str("occurred"), out var time) ? time : null;

    // A local time without an offset cannot be compared to a server-side boundary.
    DateTimeOffset? TimestampWithZone
    {
        get
        {
            var text = p.Str("occurred");
            if (!text.Contains('T') || !(text.EndsWith('Z') ||
                (text.Length >= 6 && text[^6] is '+' or '-' && text[^3] == ':'))) return null;
            return Occurrence;
        }
    }

    async Task Offline()
    {
        Running();
        var grant = p.Need("grant");
        var g = await store.Stock.LockGrant(grant, batch, device, action == "reconcile");
        lot = g.Str("lot");
        sourceDevice = g.Str("source_device");
        var aid = g.Str("allocation");
        var reservation = new OfflineReservation(grant, g.Str("owner_login"), g.Str("terminal"), g.Num("qty"), g.Flag("blocked"), Window(g));
        if (action == "reconcile")
        {
            note = grant + " · " + p.Need("note");
            Require(decimal.TryParse(p.Need("qty"), NumberStyles.Float, CultureInfo.InvariantCulture, out var actual), "实耗须为预留范围内的整数");
            reservation.CheckReconciliation(actual);
            await store.Stock.Reconcile(aid, actual, reservation.Remaining);
            await store.Stock.CloseGrant(grant);
            return;
        }
        reservation.Authorize(actor, p.Need("terminal"), action == "hold");
        if (action == "hold")
        {
            await store.Stock.Hold(grant);
            qty = 0;
            note = "现场停用 · " + grant + " · " + p.Need("occurred");
            return;
        }
        if (action == "sync")
        {
            var now = DateTimeOffset.UtcNow;
            DateTimeOffset? boundary = DateTimeOffset.TryParse(g.Str("filled_at"), out var time) ? time : null;
            if (Limit.MaxQuantity is { } maximum && (g.Flag("cutoff") || b.Num("qty") >= maximum)
                && reservation.NeedsReview(TimestampWithZone, boundary, now))
            {
                // Persist a hold instead of posting consumption. Return the rejection
                // only after commit so retries and supervisors see the same decision.
                await store.Stock.Hold(grant);
                action = "hold";
                note = $"严格分批待核账 · {grant} · 申报 {qty} · 发生 {p.Str("occurred")} · 截止 {boundary:O}";
                qty = 0;
                response["ok"] = false;
                response["syncReview"] = "已达到严格分批数量或无法核实发生时间，原记录已保留，请主管核账";
                return;
            }
            await ValidLot();
            var when = reservation.Consume(Units, Occurrence, now, Limit);
            await store.Stock.UseGrant(grant);
            await store.Stock.ConsumeReserved(aid);
            response["grant"] = grant;
            response["remaining"] = reservation.Remaining;
            note = when.ToString("O");
        }
        else
        {
            qty = reservation.Remaining;
            await store.Stock.ReturnReserved(aid, qty);
            await store.Stock.CloseGrant(grant);
        }
    }
}
