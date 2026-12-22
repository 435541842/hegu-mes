namespace Hegu.MES.Infrastructure;

sealed class Inventory(Db db) : IInventory
{
    public async Task Partner(string kind, string name)
    {
        if (kind is not ("供应商" or "客户")) throw new Rule("请指定客商类型");
        await db.Exec("insert into partners(kind,name) values(@kind,@name) on conflict do nothing", new { kind, name });
    }

    public async Task<WarehouseLot> Lock(string lot)
    {
        var row = await db.Get("""
            select l.qty,l.zone,l.revision,m.kind from lots l join materials m on m.code=l.material
            where l.code=@lot for update of l
            """, new { lot });
        return new WarehouseLot(lot, row.Str("kind"), row.Str("zone"), row["revision"]!.GetValue<long>(), row.Num("qty"));
    }

    public async Task<(LotBalance, bool)> ReadBalance(string lot)
    {
        var row = await db.Get("""
            select row_to_json(b) balance,l.expires<current_date expired from lot_balance(@lot) b
            join lots l on l.code=b.lot
            """, new { lot });
        var balance = System.Text.Json.JsonSerializer.Deserialize<LotBalance>(
            row["balance"]!.ToJsonString(), System.Text.Json.JsonSerializerOptions.Web)!;
        return (balance, row.Flag("expired"));
    }

    public async Task SaveReturn(string id, WarehouseLot item, string mode, string slip)
    {
        if (await db.Exec("""
            insert into supplier_returns(id,lot,zone,mode,slip) values(@id,@lot,@zone,@mode,@slip)
            on conflict(lot,slip) do nothing
            """, new { id, lot = item.Id, item.Zone, mode, slip }) != 1)
            throw new Rule("该物料批号的退货单号已登记，请核对原单", 409);
        await db.Exec("update lots set qty=@OnHand where code=@Id", new { item.OnHand, item.Id });
    }

    public async Task<SupplierReturn> LockReturn(string id)
    {
        // Wait first, then take a fresh READ COMMITTED snapshot of previous arrivals.
        await db.Get("select id from supplier_returns where id=@id for update", new { id });
        var r = await db.Get("select * from supplier_return_history where id=@id", new { id });
        return new SupplierReturn(id, r.Str("slip"), r.Str("lot"), r.Str("mode"), r.Str("material"),
            r.Str("supplier"), r.Str("zone"), r.Num("remaining"));
    }

    public async Task ReceiveReplacement(SupplierReturn order, string lot, DateOnly made, decimal qty)
    {
        if (await db.Exec("""
            insert into lots(code,material,supplier,made,expires,received,qty,zone,received_at,frozen)
            select @lot,@material,@supplier,@made,@made+days,@qty,@qty,@zone,now(),true
            from materials where code=@material and @made<=current_date and @made+days>=current_date
            """, new { lot, order.Material, order.Supplier, made, qty, order.Zone }) != 1)
            throw new Rule("请核对生产日期，不能接收过期或未来生产的换货");
    }

    public async Task SaveReplacement(string id, string returnId, string lot, string slip)
    {
        await db.Exec("""
            insert into incoming_lots(lot,po,replacement,verdict)
            select @lot,i.po,true,'待检' from supplier_returns r join incoming_lots i on i.lot=r.lot where r.id=@returnId
            """, new {lot, returnId});
        if (await db.Exec("""
            insert into replacements(id,return_id,lot,slip) values(@id,@returnId,@lot,@slip)
            on conflict(return_id,slip) do nothing
            """, new { id, returnId, lot, slip }) != 1)
            throw new Rule("该换货单的送货单号已登记，请核对原单", 409);
    }

    public Task<bool> HasPending(string lot) =>
        db.Exists("select 1 from stock_counts where lot=@lot and status='待确认'", new { lot });

    public async Task<StockCount> LockPending(string lot, string count)
    {
        var row = await db.Get("""
            select zone,revision,book,counted from stock_counts where id=@count and lot=@lot and status='待确认' for update
            """, new { lot, count });
        return new StockCount(count, lot, row.Str("zone"), row["revision"]!.GetValue<long>(), row.Num("book"), row.Num("counted"));
    }

    public Task ChangeZone(WarehouseLot lot) =>
        db.Exec("update lots set zone=@Zone where code=@Id", new { lot.Id, lot.Zone });

    public Task SaveCount(StockCount count) =>
        db.Exec("""
            insert into stock_counts(id,lot,zone,revision,book,counted,status)
            values(@Id,@Lot,@Zone,@Revision,@Book,@Counted,@Status)
            """, count);

    public async Task Resolve(StockCount count, string decision, string operation)
    {
        if (decision == "通过" && await db.Exec("""
            update lots set qty=@Counted where code=@Lot and revision=@Revision and qty=@Book and zone=@Zone
            """, count) != 1) throw new Rule("盘点版本已变化", 409);
        if (await db.Exec("""
            update stock_counts set status=@decision,review=@operation where id=@id and status='待确认'
            """, new { decision, operation, id = count.Id }) != 1) throw new Rule("盘点已处理", 409);
    }
}
