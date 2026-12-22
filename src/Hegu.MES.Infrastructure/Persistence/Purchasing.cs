namespace Hegu.MES.Infrastructure;

sealed partial class Purchasing(Db db) : IPurchasing
{
    public async Task Create(PurchaseOrder order, decimal? price, DateOnly due, DateOnly? needDay, decimal? openQty, string offer,string reason)
    {
        var material = order.Material;
        await CheckSupplier(order.Supplier);
        string? inquiry = null;
        if (offer != "")
        {
            inquiry = await db.Scalar("""
                select q.code from inquiries q join offers o on q.code=o.inquiry
                where o.code=@offer and q.material=@material and q.qty=@qty and q.zone=@zone
                and o.supplier=@supplier and o.price=@price and o.delivery=@due and o.valid>=current_date for update of q
                """, new { offer, material, order.Qty, order.Zone, order.Supplier, price, due });
            if (inquiry == "" || await Selected(inquiry)) throw new Rule("报价过期、已选用或与采购内容不符",409);
        }
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(@material,444779008))", new { material });
        if (needDay != null && await db.Exists("""
            select 1 from purchase_orders where material=@material and status in ('待审批','已批准','部分到货')
            having count(*) filter(where status='待审批')>0 or coalesce(sum(qty-received),0)<>@open
            """, new { material, open = openQty }))
            throw new Rule("已有待审批单或在途数量变化，请刷新物料需求后核对", 409);
        await db.Exec("""
            insert into purchase_orders(code,material,supplier,zone,qty,price,due,need_day,requester,status,inquiry,offer)
            values(@code,@material,@supplier,@zone,@qty,@price,@due,@needDay,@requester,@status,@inquiry,nullif(@offer,''))
            """, new { order.Code, material, order.Supplier, order.Zone, order.Qty, price, due, needDay, order.Requester, order.Status, inquiry, offer });
        await Workflow.Start(db,"采购",order.Requester,order.Code+" · "+material+" · "+order.Supplier,
            price*order.Qty,order.Code,new{order.Zone,order.Qty,price,due,order.Material,order.Supplier,note=reason},order.Zone);
    }

    public async Task<PurchaseOrder> Lock(string code)
    {
        var r = await db.Get("select * from purchase_orders where code=@code for update", new { code });
        return new(code, r.Str("material"), r.Str("supplier"), r.Str("zone"), r.Num("qty"), r.Num("received"), r.Str("status"), r.Str("requester"), r.Int("revision"));
    }
    public async Task Change(PurchaseOrder order, PurchaseOrder next, string actor, string operation, string reason)
    {
        if(next.Status=="已撤销")await Workflow.CancelPurchase(db,order.Code,actor,operation,reason);
        if(order.Status=="待审批" && await db.Exists("select 1 from wf_cases where reference=@code and kind='采购' and status='待审批'",new{order.Code}))
            throw new Rule("该采购单已进入流程审批，请在流程审批中办理",409);
        if (await db.Exec("""
            update purchase_orders set status=@status,received=@received,revision=@newRevision,updated=now(),
              reviewer=case when @status in ('已批准','已驳回') then @actor else reviewer end
            where code=@code and revision=@revision
            """, new { next.Status, actor, next.Received, newRevision = next.Revision, order.Code, order.Revision }) != 1) throw new Rule("采购单已变化", 409);
    }
    public async Task Record(string operation, string code, int revision, string status, string lot)
    {
        await db.Exec("insert into purchase_history(operation,po,revision,status,lot) values(@operation,@code,@revision,@status,nullif(@lot,''))", new { operation, code, revision, status, lot });
    }
    public async Task CheckDate(string material, DateOnly made)
    {
        if (!await db.Exists("select 1 from materials where code=@material and @made<=current_date and @made+days>=current_date", new { material, made }))
            throw new Rule("生产日期不能在未来，过期物料禁止收货");
    }
}
