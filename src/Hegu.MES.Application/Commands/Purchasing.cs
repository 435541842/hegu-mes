namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task Purchasing(IOperationRequest? input)
    {
        Require(batch == "" && wo == "" && (lot == "" || action == "poReceive"), "采购操作不能附带其他单据");
        var repo = store.Purchasing;
        var reason = p.Need("note");
        string status, po;
        int revision;
        if (input is PurchaseRequest create)
        {
            var material = p.Need("material");
            var kind = await store.Catalog.MaterialKind(material);
            Require(kind != "" && kind != "半成品", "请选择已建档的外购物料");
            var zone = WarehousePolicy.Zone(p.Need("zone"), kind);
            var supplier = p.Need("supplier");
            qty = WarehousePolicy.DecimalValue(p.Need("qty"), 3, false);
            if (create.Price.HasValue) WarehousePolicy.DecimalValue(p.Need("price"), 4, true);
            DateOnly? need = string.IsNullOrEmpty(create.NeedDay) ? null : PlanDay(create.NeedDay, true);
            if (need != null) Require(create.OpenQty.HasValue, "请重新读取计划的在途数量");
            po = Code("PO");
            var order = PurchaseOrder.Submit(po, material, supplier, zone, qty, actor);
            status = order.Status; revision = order.Revision;
            await repo.Create(order, create.Price, PlanDay(create.Due), need, create.OpenQty, p.Str("offer"),reason);
            note = $"{po} · {material} · {supplier} · {zone} · {reason}";
        }
        else
        {
            po = p.Need("po");
            var processing = new Modules.Purchasing.PurchaseProcessing(repo);
            PurchaseOrder order;
            if (input is PurchaseReceipt receive)
            {
                qty = WarehousePolicy.DecimalValue(p.Need("qty"), 3, false);
                if (lot == "") lot = Code("L");
                order = await processing.Receive(po, actor, p.Int("revision"), id, reason, lot,
                    PlanDay(receive.Made, true), qty, store.Stock, store.Inventory);
                response["inspection"] = "待检";
                response["lot"] = lot;
            }
            else
            {
                qty = 0;
                order = await processing.Decide(po, action, actor, p.Int("revision"), id, reason);
            }
            status = order.Status; revision = order.Revision;
            note = $"{po} · {order.Material} · {status} · {reason}";
        }
        response["po"] = po; response["revision"] = revision; response["status"] = status;
        await Event(); logged = true;
        await repo.Record(id, po, revision, status, lot);
    }
}
