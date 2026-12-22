namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task Warehouse(IOperationRequest? input)
    {
        var inventory = store.Inventory;
        switch (input)
        {
            case SupplierReturnRequest shipment:
                {
                    Require(batch == "" && wo == "", "供应商退货不能指定生产批次或工单");
                    Require(!await store.Intermediate.Internal(lot), "自制半成品不可退给供应商");
                    var item = await inventory.Lock(lot);
                    var (balance, expired) = await inventory.ReadBalance(lot);
                    qty = shipment.Qty;
                    item.ReturnToSupplier(shipment.Revision, qty, balance, expired, await store.Purchasing.Disposition(lot) == "不合格");
                    await store.Storage.CheckAvailable(lot,"",item.OnHand);
                    var slip = shipment.Slip.Trim();
                    note = $"{shipment.Mode} · {slip} · {item.Zone} · {shipment.Note.Trim()}";
                    await Event(); logged = true;
                    await inventory.SaveReturn(id, item, shipment.Mode, slip);
                    response["lot"] = lot;
                    response["onHand"] = item.OnHand;
                    response["remaining"] = shipment.Mode == "换货" ? qty : 0;
                    break;
                }
            case ReplacementRequest receipt:
                {
                    Require(batch == "" && wo == "" && lot == "" && p.Str("material") == "" && p.Str("supplier") == ""
                        && p.Str("zone") == "", "换货按原单入库，不允许指定批号、物料、供应商、仓区或生产单据");
                    var order = await inventory.LockReturn(receipt.ReturnId.Trim());
                    qty = receipt.Qty;
                    var remaining = order.AfterReceipt(qty);
                    Require(DateOnly.TryParseExact(receipt.Made, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var made), "生产日期无效");
                    lot = Code("L");
                    await inventory.ReceiveReplacement(order, lot, made, qty);
                    original = order.Id;
                    var slip = receipt.Slip.Trim();
                    note = $"换货到货 · {slip} · 原单 {order.Slip} · 原批号 {order.Lot} · 冻结待检";
                    await Event(); logged = true;
                    await inventory.SaveReplacement(id, order.Id, lot, slip);
                    response["lot"] = lot;
                    await store.Qms.CheckDirectReceipt(order.Material,lot);
                    response["remaining"] = remaining;
                    response["frozen"] = true;
                    break;
                }
            case MoveRequest move:
                {
                    var item = await inventory.Lock(lot);
                    Require(await store.Purchasing.Disposition(lot) is not ("待检" or "不合格"), "待检或不合格来料不可移库");
                    var origin = item.Zone;
                    item.Move(move.Revision, move.Zone.Trim());
                    await store.Storage.CheckAvailable(lot,"",0);
                    await inventory.ChangeZone(item);
                    note = $"{origin} → {item.Zone} · {move.Note.Trim()}";
                    qty = item.OnHand;
                    break;
                }
            case CountRequest count:
                {
                    var item = await inventory.Lock(lot);
                    Require(!await store.Intermediate.Pending(lot), "待检半成品请先完成质检放行");
                    var actual = count.Qty ?? throw new Rule("请输入实盘数量");
                    var reason = count.Note?.Trim() ?? "";
                    var draft = item.Count(id, count.Revision, actual, reason, await inventory.HasPending(lot));
                    note = $"{item.Zone} · 账面 {draft.Book} · 实盘 {draft.Counted} · {reason}";
                    qty = actual;
                    await Event(); logged = true;
                    await inventory.SaveCount(draft);
                    response["status"] = draft.Status;
                    response["difference"] = draft.Difference;
                    break;
                }
            case ReviewRequest review:
                {
                    var item = await inventory.Lock(lot);
                    var pending = await inventory.LockPending(lot, review.Count.Trim());
                    var decision = review.Decision.Trim();
                    qty = item.Review(pending, decision);
                    note = $"盘点{decision} · {pending.Id} · {review.Note.Trim()}";
                    await Event(); logged = true;
                    await store.Storage.Review(pending,decision,actor,id);
                    await inventory.Resolve(pending, decision, id);
                    response["adjustment"] = qty;
                    response["onHand"] = item.OnHand;
                    break;
                }
            case ReceiveRequest receive:
                {
                    if (lot == "") lot = Code("L");
                    var mat = receive.Material.Trim();
                    var supplier = receive.Supplier.Trim();
                    var kind = await store.Catalog.MaterialKind(mat);
                    Require(kind != "半成品", "半成品须通过生产结批入库");
                    var zone = WarehousePolicy.Zone(receive.Zone?.Trim() ?? "", kind);
                    await inventory.Partner("供应商", supplier);
                    qty = receive.Qty;
                    Require(qty > 0, "收货数量必须大于零");
                    Require(DateOnly.TryParse(receive.Made, out var made), "生产日期无效");
                    Require(await store.Stock.Receive(lot, mat, supplier, made, qty, zone) == 1, "物料未建档或生产日期晚于今天");
                    await store.Qms.CheckDirectReceipt(mat,lot);
                    note = supplier + " · " + zone;
                    response["lot"] = lot;
                    break;
                }
            case null when action == "partner":
                await inventory.Partner(p.Need("partnerKind"), p.Need("name"));
                note = p.Str("partnerKind") + " · " + p.Str("name");
                qty = 0;
                break;
            default: throw new Rule("无法识别仓库操作");
        }
    }
}
