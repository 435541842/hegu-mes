namespace Hegu.MES.Infrastructure;

sealed partial class Purchasing
{
    Task GuardVendor(string supplier) =>
        db.Exec("select pg_advisory_xact_lock(hashtextextended(@supplier,21921))", new {supplier});

    public async Task SaveVendor(VendorRequest vendor, string actor, DateOnly valid)
    {
        var supplier = vendor.Supplier.Trim();
        await GuardVendor(supplier);
        var args = new {supplier, contact=vendor.Contact.Trim(), phone=vendor.Phone.Trim(), certificate=vendor.Certificate.Trim(),
            valid, vendor.Enabled, vendor.Revision, actor, note=vendor.Note.Trim()};
        var count = await db.Exec(vendor.Revision == 0 ? """
           insert into vendors(supplier,contact,phone,certificate,valid,enabled,revision,editor,note)
           values(@supplier,@contact,@phone,@certificate,@valid,@enabled,1,@actor,@note) on conflict do nothing
           """ : """
           update vendors set contact=@contact,phone=@phone,certificate=@certificate,valid=@valid,enabled=@enabled,
            revision=revision+1,editor=@actor,note=@note,updated=now() where supplier=@supplier and revision=@revision
           """, args);
        if (count != 1) throw new Rule("供应商已存在或档案已更新，请刷新",409);
    }

    public async Task CheckSupplier(string supplier)
    {
        await GuardVendor(supplier);
        if (await db.Exists("select 1 from vendors where supplier=@supplier and (not enabled or valid<current_date)", new {supplier}))
            throw new Rule("供应商已停用或资质过期，请先复核");
    }

    public Task Inquire(string code, string material, decimal qty, string zone, DateOnly due, string actor, string note) =>
        db.Exec("insert into inquiries(code,material,qty,zone,due,actor,note) values(@code,@material,@qty,@zone,@due,@actor,@note)",
            new {code,material,qty,zone,due,actor,note});

    Task<bool> Selected(string inquiry) => db.Exists("""
        select 1 from purchase_orders where inquiry=@inquiry and status not in ('已驳回','已撤销')
        """, new {inquiry});

    public async Task Quote(string code, string inquiry, string supplier, decimal price, DateOnly delivery, DateOnly valid, string actor, string note)
    {
        await CheckSupplier(supplier);
        await db.Get("select code from inquiries where code=@inquiry for update",new {inquiry});
        if (await Selected(inquiry)) throw new Rule("该询价已选用",409);
        if (await db.Exec("""
            insert into offers(code,inquiry,supplier,price,delivery,valid,actor,note)
            select @code,@inquiry,@supplier,@price,@delivery,@valid,@actor,@note from vendors where supplier=@supplier
            on conflict do nothing
            """, new {code,inquiry,supplier,price,delivery,valid,actor,note}) != 1)
            throw new Rule("请先建档，同一供应商每单只能报价一次",409);
    }

    public async Task Queue(string po, string lot)
    {
        await db.Exec("update lots set frozen=true where code=@lot", new {lot});
        await db.Exec("insert into incoming_lots(lot,po,verdict,replacement) values(@lot,@po,'待检',false)", new {lot,po});
    }

    public async Task<string> Disposition(string lot)
    {
        await db.Get("select code from lots where code=@lot for update", new {lot});
        return await db.Scalar("select verdict from incoming_lots where lot=@lot",new {lot});
    }

    public async Task Inspect(string lot, string verdict, string report, string actor, string note)
    {
        if (await Disposition(lot) != "待检") throw new Rule("批次非待检状态，请刷新",409);
        if (verdict == "合格" && await db.Exec("""
            update lots set frozen=false where code=@lot and frozen and expires>=current_date and qty=received
            and not exists(select 1 from stock_counts where lot=@lot and status='待确认')
            """,new {lot}) != 1) throw new Rule("来料已过期或库存异常，禁止放行");
        await db.Exec("""
            update incoming_lots set verdict=@verdict,inspector=@actor,inspected=now(),report=@report,note=@note where lot=@lot
            """, new {lot,verdict,actor,report,note});
    }

    public async Task<string> Match(string po,string snapshot,long previous,decimal claimed,string reference,string actor,string note)
    {
        await Lock(po);
        var row = await db.Get("""
          select accepted,price,ready,snapshot,coalesce((select max(id) from purchase_checks where po=@po),0) prior
          from purchase_totals where code=@po
          """,new {po});
        var statement = new PurchaseStatement(row.Str("snapshot"), (long)row.Num("prior"), row.Flag("ready"),
            row.Num("accepted"), row.Num("price"));
        var result = statement.Compare(snapshot, previous, claimed);
        var payable = statement.Payable;
        await db.Exec("""
            insert into purchase_checks(po,snapshot,payable,claimed,reference,actor,note)
            values(@po,@snapshot,@payable,@claimed,@reference,@actor,@note)
            """, new {po,snapshot,payable,claimed,reference,actor,note});
        return result;
    }
}
